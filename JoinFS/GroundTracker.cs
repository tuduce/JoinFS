using System;

namespace JoinFS
{
    /// <summary>
    /// What <see cref="GroundPlacement"/> needs to know about one remote aircraft between samples:
    /// the local simulator's ground and CG height for the shown model, the slope of the sender's
    /// ground along its track, and the sender's CG height when it does not send one.
    ///
    /// The local values are written only by the simulator's own reports of the object
    /// (<see cref="OnLocalReading"/>), never by what JoinFS sets on it: a position reset carries the
    /// sender's ground and no CG height, and placing the next sample by those moved the aircraft,
    /// which caused the next reset.
    /// </summary>
    public sealed class GroundTracker
    {
        /// <summary>
        /// How close the object in the local sim must be to a sample (metres) for its own ground
        /// reading to count as the ground under the aircraft. Swift keeps elevations for 50 m.
        /// </summary>
        public const double LocalGroundRadius = 50.0;

        /// <summary>Seconds the difference between the local and the sender's ground is smoothed over: the ground readings carry noise</summary>
        public const double OffsetSmoothingSeconds = 0.3;

        /// <summary>Seconds a sender's CG height is learned over, while it stands on the ground</summary>
        public const double RestSmoothingSeconds = 1.0;

        /// <summary>Metres the sender travels between two measurements of its ground's slope</summary>
        public const double SlopeBaseline = 2.0;

        /// <summary>Steepest slope followed, metres of ground per metre travelled</summary>
        public const double MaximumSlope = 0.3;

        /// <summary>Below this ground speed (m/s) the aircraft has no track to measure along</summary>
        public const double MinimumSpeed = 0.5;

        const double EarthRadius = 6371009.0;

        /// <summary>A sample of a remote aircraft: angles in radians, heights in metres, velocity in m/s</summary>
        /// <param name="Ground">The sender's ground under the aircraft</param>
        /// <param name="CgHeight">The sender's CG height above its wheels; NaN when it does not send one</param>
        /// <param name="OnGround">The sender reports the aircraft on the ground</param>
        public readonly record struct Sample(double Latitude, double Longitude, double Altitude, double Ground, double CgHeight,
            bool OnGround, double VelocityEast, double VelocityNorth);

        // the local sim's last report of the object
        bool hasLocal;
        double localLatitude, localLongitude, localGround;

        // the sender's ground slope along its track, and where it was last measured from
        double anchorLatitude = double.NaN, anchorLongitude, anchorGround;
        double slope;

        // a CG height learned for a sender that does not send one
        double learnedCgHeight = double.NaN;
        double learnedTime = double.NaN;
        bool sampled;

        // local ground less the sender's ground, smoothed
        double groundOffset = double.NaN;
        double groundOffsetTime = double.NaN;

        /// <summary>The shown model's CG height as the local sim reported it, metres; NaN until it has</summary>
        public double LocalCgHeight { get; private set; } = double.NaN;

        /// <summary>The sender's ground slope along its track, metres per metre travelled</summary>
        public double Slope => slope;

        /// <summary>The local sim reported the object: where it is, the ground under it and its CG height (NaN or 0 when not known yet)</summary>
        public void OnLocalReading(double latitude, double longitude, double ground, double cgHeight)
        {
            hasLocal = true;
            localLatitude = latitude;
            localLongitude = longitude;
            localGround = ground;
            // the CG height belongs to the model and does not change: keep the last real value
            if (GroundPlacement.IsCgHeight(cgHeight))
            {
                LocalCgHeight = cgHeight;
            }
        }

        /// <summary>A new object was created in the local sim: the readings of the one before no longer hold (it may be another model)</summary>
        public void OnCreatedInSim()
        {
            hasLocal = false;
            LocalCgHeight = double.NaN;
            groundOffset = double.NaN;
        }

        /// <summary>
        /// Take a sample in, and return the local ground under it, metres; NaN when the local sim has
        /// not reported the object near it.
        ///
        /// The object is not where the sample is: it is drawn where the aircraft is now, further along
        /// the track. On a slope the ground there is not the ground under the sample, and taking one for
        /// the other put the aircraft above a rising runway and into a falling one. So the local reading
        /// is moved back along the track by the slope of the sender's own ground.
        /// </summary>
        public double Track(in Sample sample)
        {
            FollowSlope(sample);
            if (hasLocal == false)
            {
                return double.NaN;
            }
            Offset(sample.Latitude, sample.Longitude, localLatitude, localLongitude, out double east, out double north);
            if (Math.Sqrt(east * east + north * north) >= LocalGroundRadius)
            {
                return double.NaN;
            }
            double speed = Math.Sqrt(sample.VelocityEast * sample.VelocityEast + sample.VelocityNorth * sample.VelocityNorth);
            // how far along the track the object is ahead of the sample
            double along = speed < MinimumSpeed ? 0.0 : (east * sample.VelocityEast + north * sample.VelocityNorth) / speed;
            return localGround - slope * along;
        }

        /// <summary>
        /// The height to show the aircraft at
        /// </summary>
        /// <param name="localGround">The local ground under the sample (<see cref="Track"/>), NaN to place without one</param>
        /// <param name="classCode">The ICAO aircraft description, for a CG height the local sim has not reported</param>
        /// <param name="adjustment">The Adjust Height value for the shown model, metres</param>
        /// <param name="platform">The sender is on an elevated platform</param>
        /// <param name="now">Local time, seconds</param>
        public GroundPlacement.Result Place(in Sample sample, double localGround, string classCode, double adjustment, bool platform, double now)
        {
            double cgHeight = GroundPlacement.CgHeight(LocalCgHeight, classCode, out GroundPlacement.CgSource cgSource);
            double senderCgHeight = SenderCgHeight(sample, cgHeight, platform, now);

            if (double.IsNaN(localGround) || platform)
            {
                groundOffset = double.NaN;
            }
            else
            {
                groundOffset = Smooth(groundOffset, localGround - sample.Ground, now - groundOffsetTime, OffsetSmoothingSeconds);
                groundOffsetTime = now;
            }

            GroundPlacement.Result result = GroundPlacement.Place(sample.Altitude, sample.Ground, senderCgHeight, localGround, groundOffset,
                cgHeight, cgSource, adjustment, platform);
            if (result.Weight <= 0.0)
            {
                // far from the ground: a later approach starts fresh, not from the offset of another place
                groundOffset = double.NaN;
            }
            return result;
        }

        /// <summary>
        /// The sender's CG height: the one it sends, else the height it stands at on the ground,
        /// else that of the shown model
        /// </summary>
        double SenderCgHeight(in Sample sample, double localCgHeight, bool platform, double now)
        {
            bool first = sampled == false;
            sampled = true;
            if (GroundPlacement.IsCgHeight(sample.CgHeight))
            {
                return sample.CgHeight;
            }
            double height = sample.Altitude - sample.Ground;
            // on a platform the height above its ground is the platform's, not the aircraft's
            if (sample.OnGround && platform == false && GroundPlacement.IsCgHeight(height))
            {
                // already standing when first seen: that is its height. Later it is learned gradually
                // from what was assumed until then, so that touching down shows no step
                learnedCgHeight = first ? height
                    : Smooth(double.IsNaN(learnedCgHeight) ? localCgHeight : learnedCgHeight, height, now - learnedTime, RestSmoothingSeconds);
                learnedTime = now;
            }
            return double.IsNaN(learnedCgHeight) ? localCgHeight : learnedCgHeight;
        }

        /// <summary>Measure the slope of the sender's ground each time it has travelled <see cref="SlopeBaseline"/></summary>
        void FollowSlope(in Sample sample)
        {
            double distance = double.NaN;
            if (double.IsNaN(anchorLatitude) == false)
            {
                Offset(anchorLatitude, anchorLongitude, sample.Latitude, sample.Longitude, out double east, out double north);
                distance = Math.Sqrt(east * east + north * north);
                if (distance < SlopeBaseline)
                {
                    return;
                }
            }
            // the first sample, or one far from the last (the aircraft was moved): no slope known
            slope = double.IsNaN(distance) || distance > LocalGroundRadius
                ? 0.0
                : Math.Clamp((sample.Ground - anchorGround) / distance, -MaximumSlope, MaximumSlope);
            anchorLatitude = sample.Latitude;
            anchorLongitude = sample.Longitude;
            anchorGround = sample.Ground;
        }

        /// <summary>
        /// Move a smoothed value toward a new one: the whole way when there is no value yet, else by
        /// the share that <paramref name="dt"/> is of the smoothing time (at any update rate)
        /// </summary>
        public static double Smooth(double smoothed, double value, double dt, double seconds)
        {
            if (double.IsNaN(smoothed))
            {
                return value;
            }
            // no time known, or a clock going back: no move
            if (double.IsNaN(dt) || dt <= 0.0)
            {
                return smoothed;
            }
            return smoothed + (value - smoothed) * (1.0 - Math.Exp(-dt / seconds));
        }

        /// <summary>Metres east and north from one place to another (radians)</summary>
        static void Offset(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude, out double east, out double north)
        {
            double dLon = toLongitude - fromLongitude;
            if (dLon > Math.PI) dLon -= 2.0 * Math.PI;
            else if (dLon < -Math.PI) dLon += 2.0 * Math.PI;
            east = EarthRadius * dLon * Math.Cos(fromLatitude);
            north = EarthRadius * (toLatitude - fromLatitude);
        }
    }
}
