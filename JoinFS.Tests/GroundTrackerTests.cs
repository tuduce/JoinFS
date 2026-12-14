using System;
using Xunit;

namespace JoinFS.Tests
{
    /// <summary>
    /// GroundTracker: the local ground under a sample, the sender's CG height, and the placement of
    /// an aircraft over a run of samples
    /// </summary>
    public class GroundTrackerTests
    {
        const double MetresPerRadian = 6371009.0;
        const double Latitude = 0.8;
        const double Longitude = 0.1;
        const double Cg = 1.2;
        /// <summary>Samples arrive at 20 Hz</summary>
        const double Dt = 0.05;

        /// <summary>A sample <paramref name="north"/> metres up the track, which runs north</summary>
        static GroundTracker.Sample Sample(double north, double ground, double height, double speed = 0.0, double cg = Cg, bool onGround = true) =>
            new(Latitude + north / MetresPerRadian, Longitude, ground + height, ground, cg, onGround, 0.0, speed);

        static void Reading(GroundTracker tracker, double north, double ground, double cg = Cg) =>
            tracker.OnLocalReading(Latitude + north / MetresPerRadian, Longitude, ground, cg);

        [Fact]
        public void Before_the_sim_reports_the_object_there_is_no_local_ground()
        {
            var tracker = new GroundTracker();

            Assert.True(double.IsNaN(tracker.Track(Sample(0.0, 100.0, Cg))));
        }

        [Fact]
        public void A_reading_far_from_the_sample_is_not_the_ground_under_it()
        {
            var tracker = new GroundTracker();
            Reading(tracker, GroundTracker.LocalGroundRadius + 1.0, 100.0);

            Assert.True(double.IsNaN(tracker.Track(Sample(0.0, 100.0, Cg))));
        }

        [Fact]
        public void A_new_object_in_the_sim_starts_without_the_readings_of_the_one_before()
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 100.0);
            tracker.OnCreatedInSim();

            Assert.True(double.IsNaN(tracker.Track(Sample(0.0, 100.0, Cg))));
            Assert.True(double.IsNaN(tracker.LocalCgHeight));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(0.0)]
        public void The_cg_height_keeps_its_last_real_value(double missing)
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 100.0, 1.8);
            Reading(tracker, 0.0, 100.0, missing);

            Assert.Equal(1.8, tracker.LocalCgHeight);
        }

        /// <summary>
        /// Roll along a runway of constant slope, the object drawn where the aircraft is now (ahead of
        /// each sample), and return the largest distance of the placed wheels from the local runway
        /// </summary>
        static double LargestWheelError(double slope, double speed, double ahead, double localSlope)
        {
            var tracker = new GroundTracker();
            double worst = 0.0;
            for (int i = 0; i < 200; i++)
            {
                double north = i * Dt * speed;
                // the object stands where the aircraft is now, and the sim reports the local ground there
                Reading(tracker, north + ahead, 500.0 + localSlope * (north + ahead));
                var sample = Sample(north, 300.0 + slope * north, Cg, speed);
                double localGround = tracker.Track(sample);
                double altitude = tracker.Place(sample, localGround, "L1P", 0.0, false, i * Dt).Altitude;
                // once the slope has been measured
                if (i > 20)
                {
                    worst = Math.Max(worst, Math.Abs(altitude - Cg - (500.0 + localSlope * north)));
                }
            }
            return worst;
        }

        [Theory]
        [InlineData(0.185)]  // up Courchevel
        [InlineData(-0.185)] // and down
        [InlineData(0.0)]
        public void On_a_steep_runway_the_wheels_stay_on_the_local_ground(double slope)
        {
            // 25 m/s, the object 2.5 m ahead of each sample (0.1 s): taking the ground there for the ground
            // under the sample would be 0.46 m off
            Assert.InRange(LargestWheelError(slope, speed: 25.0, ahead: 2.5, localSlope: slope), 0.0, 0.02);
        }

        [Fact]
        public void A_reversing_aircraft_is_followed_down_the_slope_too()
        {
            Assert.InRange(LargestWheelError(0.1, speed: -3.0, ahead: -0.3, localSlope: 0.1), 0.0, 0.02);
        }

        [Fact]
        public void A_step_in_the_senders_ground_is_not_followed_as_a_slope()
        {
            var tracker = new GroundTracker();
            tracker.Track(Sample(0.0, 100.0, Cg, 20.0));
            // the edge of a building: 30 m up within a metre or two
            tracker.Track(Sample(3.0, 130.0, Cg, 20.0));

            Assert.Equal(GroundTracker.MaximumSlope, tracker.Slope);
        }

        [Fact]
        public void A_standing_aircraft_takes_the_reading_as_it_is()
        {
            var tracker = new GroundTracker();
            // it rolled up a slope and stopped; the object stands a metre off
            for (int i = 0; i < 10; i++)
            {
                tracker.Track(Sample(i * 1.0, 100.0 + 0.1 * i, Cg, 20.0));
            }
            Reading(tracker, 10.0, 101.0);

            Assert.Equal(101.0, tracker.Track(Sample(9.0, 100.9, Cg, 0.0)), 9);
        }

        [Fact]
        public void At_lift_off_the_wheels_leave_the_ground_with_the_senders()
        {
            var tracker = new GroundTracker();
            double previous = double.NaN;
            // rolling at 40 m/s over a local mesh 0.6 m higher, shown as a model that stands 0.5 m higher;
            // lift-off after 2 s, then climbing at 5 m/s
            for (int i = 0; i < 160; i++)
            {
                double t = i * Dt;
                double north = t * 40.0;
                double wheelHeight = Math.Max(0.0, (t - 2.0) * 5.0);
                Reading(tracker, north + 4.0, 100.6, Cg + 0.5);
                var sample = Sample(north, 100.0, Cg + wheelHeight, 40.0, onGround: wheelHeight == 0.0);
                double altitude = tracker.Place(sample, tracker.Track(sample), "L1P", 0.0, false, t).Altitude;
                double shown = altitude - 100.6 - (Cg + 0.5);

                // never held down: the shown wheels are where the sender's are, less a little as the correction fades out
                Assert.InRange(shown, wheelHeight * 0.95 - 1e-9, wheelHeight + 1e-9);
                if (double.IsNaN(previous) == false)
                {
                    // and no step: 5 m/s is 0.25 m a sample
                    Assert.InRange(altitude - previous, -1e-9, 0.26);
                }
                previous = altitude;
            }
        }

        [Fact]
        public void A_sender_without_a_cg_height_that_stands_when_first_seen_is_put_on_its_wheels()
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 100.0, 2.0);
            // an older peer, or an old recording: its reference point is 3.1 m up, and nothing says so
            var sample = Sample(0.0, 100.0, 3.1, cg: double.NaN);

            Assert.Equal(100.0 + 2.0, tracker.Place(sample, tracker.Track(sample), "L2J", 0.0, false, 0.0).Altitude, 9);
        }

        [Fact]
        public void A_sender_without_a_cg_height_lifts_off_from_the_height_it_stood_at()
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 100.0, 2.0);
            for (int i = 0; i < 20; i++)
            {
                var standing = Sample(0.0, 100.0, 3.1, cg: double.NaN);
                tracker.Place(standing, tracker.Track(standing), "L2J", 0.0, false, i * Dt);
            }
            // half a metre off the ground
            var flying = Sample(0.0, 100.0, 3.6, cg: double.NaN, onGround: false);
            double altitude = tracker.Place(flying, tracker.Track(flying), "L2J", 0.0, false, 20 * Dt).Altitude;

            // (a centimetre more: half a metre up, the correction has begun to fade out)
            Assert.InRange(altitude - (100.0 + 2.0), 0.5, 0.52);
        }

        [Fact]
        public void A_sender_without_a_cg_height_that_arrives_flying_settles_without_a_step_after_landing()
        {
            var tracker = new GroundTracker();
            double previous = double.NaN;
            double altitude = double.NaN;
            // descending at 1 m/s onto the ground, then standing: its reference point 3.1 m up, the shown model's 2.0 m
            for (int i = 0; i < 200; i++)
            {
                double t = i * Dt;
                double wheelHeight = Math.Max(0.0, 2.0 - t);
                Reading(tracker, 0.0, 100.0, 2.0);
                var sample = Sample(0.0, 100.0, 3.1 + wheelHeight, cg: double.NaN, onGround: wheelHeight == 0.0);
                altitude = tracker.Place(sample, tracker.Track(sample), "L2J", 0.0, false, t).Altitude;
                if (double.IsNaN(previous) == false)
                {
                    Assert.InRange(Math.Abs(altitude - previous), 0.0, 0.06);
                }
                previous = altitude;
            }
            // and ends up on its wheels
            Assert.Equal(100.0 + 2.0, altitude, 2);
        }

        [Fact]
        public void A_cg_height_is_not_learned_on_a_platform()
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 100.0, 1.2);
            // on a deck 10 m above its ground reading, then off it
            for (int i = 0; i < 40; i++)
            {
                var onDeck = Sample(0.0, 100.0, 11.2, cg: double.NaN);
                tracker.Place(onDeck, tracker.Track(onDeck), "H1T", 0.0, true, i * Dt);
            }
            var over = Sample(0.0, 100.0, 11.2, cg: double.NaN, onGround: false);

            // 10 m above the ground, not taken for standing on it
            Assert.Equal(10.0, tracker.Place(over, tracker.Track(over), "H1T", 0.0, false, 40 * Dt).GearHeight, 9);
        }

        [Fact]
        public void The_ground_offset_is_smoothed_and_starts_at_the_first_value()
        {
            var tracker = new GroundTracker();
            Reading(tracker, 0.0, 101.0);
            var sample = Sample(0.0, 100.0, Cg + 5.0, onGround: false);
            // the first sample takes the whole offset
            Assert.Equal(101.0 + Cg + 5.0 - 0.1, tracker.Place(sample, tracker.Track(sample), "L1P", 0.0, false, 0.0).Altitude, 9);

            // a jump in the local reading comes in over the smoothing time
            Reading(tracker, 0.0, 102.0);
            double first = tracker.Place(sample, tracker.Track(sample), "L1P", 0.0, false, Dt).Altitude;
            Assert.InRange(first - (101.0 + Cg + 5.0 - 0.1), 0.05, 0.3);
            double later = double.NaN;
            for (int i = 2; i < 60; i++)
            {
                later = tracker.Place(sample, tracker.Track(sample), "L1P", 0.0, false, i * Dt).Altitude;
            }
            Assert.Equal(102.0 + Cg + 5.0 - 0.2, later, 2);
        }

        [Theory]
        [InlineData(30)]
        [InlineData(120)]
        public void Smoothing_takes_the_same_time_at_any_update_rate(int rate)
        {
            double value = 0.0;
            for (int i = 0; i < rate; i++)
            {
                value = GroundTracker.Smooth(value, 1.0, 1.0 / rate, 0.5);
            }
            // a second is two smoothing times
            Assert.Equal(1.0 - Math.Exp(-2.0), value, 6);
        }

        [Fact]
        public void Smoothing_starts_at_the_value_and_does_not_move_without_time()
        {
            Assert.Equal(3.0, GroundTracker.Smooth(double.NaN, 3.0, double.NaN, 0.5));
            Assert.Equal(1.0, GroundTracker.Smooth(1.0, 3.0, 0.0, 0.5));
            Assert.Equal(1.0, GroundTracker.Smooth(1.0, 3.0, -1.0, 0.5));
            Assert.Equal(1.0, GroundTracker.Smooth(1.0, 3.0, double.NaN, 0.5));
        }
    }
}
