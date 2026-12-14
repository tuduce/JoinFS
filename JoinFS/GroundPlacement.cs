using System;

namespace JoinFS
{
    /// <summary>
    /// Height of a remote aircraft near the ground, by the height of its wheels. The sender's wheels
    /// are a known height above the sender's own ground: its altitude, less its ground, less the
    /// height of its reference point above its wheels (CG height). The shown model gets the same
    /// wheel height above the local ground, on its own CG height and the manual Adjust Height value.
    /// So at rest the wheels touch the local ground whichever sim and model the sender uses, a bump,
    /// a raised tail and a lift-off show as the sender flies them, and there is no step to hide at
    /// touchdown or lift-off. Higher up the correction fades out by wheel height, and from
    /// <see cref="BlendHeight"/> on the sender's altitude is shown as it is. The model never goes
    /// below the local ground plus its CG height.
    /// </summary>
    public static class GroundPlacement
    {
        /// <summary>Wheel height (metres) from which the sender's altitude is shown as it is</summary>
        public const double BlendHeight = 50.0;

        /// <summary>A CG height at or below this (metres) is a reading that has not arrived yet, not a real value</summary>
        public const double MinimumCgHeight = 0.05;

        /// <summary>A CG height above this (metres) is not one: no aircraft stands that high</summary>
        public const double MaximumCgHeight = 20.0;

        /// <summary>CG height used when nothing better is known (metres)</summary>
        public const double DefaultCgHeight = 2.5;

        /// <summary>A lift to the local ground smaller than this (metres) is not reported as <see cref="State.Underflow"/></summary>
        public const double UnderflowBand = 0.05;

        /// <summary>How the height was decided, for the ground log</summary>
        public enum State
        {
            /// <summary>No local ground known: the sender's altitude, with the adjustment near the ground</summary>
            NoElevation,
            /// <summary>High above the ground: the sender's altitude</summary>
            Airborne,
            /// <summary>On or near the ground: the sender's wheel height above the local ground</summary>
            NearGround,
            /// <summary>Lifted to the local ground + CG height</summary>
            Underflow,
            /// <summary>On an elevated platform: the sender's altitude is trusted as it is</summary>
            Platform,
        }

        /// <summary>Where the CG height came from, for the ground log</summary>
        public enum CgSource
        {
            /// <summary>Read from the shown model in the local sim</summary>
            Sim,
            /// <summary>Guessed from the aircraft class</summary>
            Guess,
        }

        /// <summary>The result of <see cref="Place"/>. Weight: how much of the correction applies, 1 on the ground down to 0 from <see cref="BlendHeight"/> on.</summary>
        public readonly record struct Result(double Altitude, double Weight, State State, CgSource CgSource, double CgHeight, double GearHeight);

        /// <summary>Whether a CG height is a real value (metres)</summary>
        public static bool IsCgHeight(double cgHeight) =>
            double.IsNaN(cgHeight) == false && cgHeight > MinimumCgHeight && cgHeight < MaximumCgHeight;

        /// <summary>
        /// The CG height to use: the shown model's own when the sim reported one, else a guess by the ICAO
        /// aircraft description (e.g. "L2J": landplane, 2 engines, jet), as Swift guesses it
        /// </summary>
        public static double CgHeight(double localCgHeight, string classCode, out CgSource source)
        {
            if (double.IsNaN(localCgHeight) == false && localCgHeight > MinimumCgHeight)
            {
                source = CgSource.Sim;
                return localCgHeight;
            }
            source = CgSource.Guess;
            return GuessCgHeight(classCode);
        }

        /// <summary>
        /// A CG height by the ICAO aircraft description: 1.5 m single engine, 2.0 m twin or turboprop,
        /// 2.5 m twin jet, 4.0 m three or more engines, 6.0 m three or more jets; 2.5 m when unknown
        /// </summary>
        public static double GuessCgHeight(string classCode)
        {
            if (string.IsNullOrEmpty(classCode) || classCode.Length < 3)
            {
                return DefaultCgHeight;
            }
            char engines = classCode[1];
            char engineType = char.ToUpperInvariant(classCode[2]);
            bool jet = engineType == 'J';
            if (engines == '1')
            {
                return 1.5;
            }
            if (engines == '2')
            {
                return jet ? 2.5 : 2.0;
            }
            if (engines >= '3' && engines <= '8')
            {
                return jet ? 6.0 : 4.0;
            }
            return DefaultCgHeight;
        }

        /// <summary>How much of the correction applies at a wheel height: all of it on the ground, none from <see cref="BlendHeight"/> on</summary>
        public static double Weight(double gearHeight) => Math.Clamp(1.0 - gearHeight / BlendHeight, 0.0, 1.0);

        /// <summary>
        /// The height to show a remote aircraft at
        /// </summary>
        /// <param name="senderAltitude">The sender's altitude, metres</param>
        /// <param name="senderGround">The sender's ground under the aircraft, metres</param>
        /// <param name="senderCgHeight">The sender's CG height above its wheels, metres</param>
        /// <param name="localGround">The local ground under the aircraft, metres; NaN when not known. The floor.</param>
        /// <param name="groundOffset">Local ground less the sender's ground, metres: <paramref name="localGround"/> less
        /// <paramref name="senderGround"/>, or a smoothed value of it</param>
        /// <param name="cgHeight">The shown model's CG height above its wheels (<see cref="CgHeight"/>), metres</param>
        /// <param name="adjustment">The Adjust Height value for the shown model, metres; fades out with the weight</param>
        /// <param name="platform">The sender is on an elevated platform: its altitude is trusted as it is</param>
        public static Result Place(double senderAltitude, double senderGround, double senderCgHeight, double localGround, double groundOffset,
            double cgHeight, CgSource cgSource, double adjustment, bool platform)
        {
            double gearHeight = ElevatedPlatformTrust.GearHeight(senderAltitude - senderGround, senderCgHeight);
            double weight = Weight(gearHeight);
            if (platform)
            {
                return new Result(senderAltitude, weight, State.Platform, cgSource, cgHeight, gearHeight);
            }
            if (double.IsNaN(localGround))
            {
                // nothing local to place it on: the sender's altitude, with the adjustment near the ground
                return new Result(senderAltitude + weight * adjustment, weight, State.NoElevation, cgSource, cgHeight, gearHeight);
            }
            // on the ground this is local ground + local CG height + adjustment + wheel height
            double altitude = senderAltitude + weight * (groundOffset + cgHeight - senderCgHeight + adjustment);
            State state = weight <= 0.0 ? State.Airborne : State.NearGround;
            // never below the local ground: the adjustment counts as far as the weight applies it, so a
            // model that hovers by its own data can still be lowered on the ground
            double floor = localGround + cgHeight + weight * adjustment;
            if (altitude < floor)
            {
                if (floor - altitude > UnderflowBand)
                {
                    state = State.Underflow;
                }
                altitude = floor;
            }
            return new Result(altitude, weight, state, cgSource, cgHeight, gearHeight);
        }
    }
}
