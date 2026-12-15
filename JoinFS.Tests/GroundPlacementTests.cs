using System;
using Xunit;

namespace JoinFS.Tests
{
    /// <summary>
    /// Ground placement of remote aircraft: the sender's wheel height above the local ground, on the
    /// shown model's own CG height; the sender's altitude high up; and a floor at the local ground
    /// </summary>
    public class GroundPlacementTests
    {
        const double Ft = 0.3048;
        // Swift's wiki: P3D at EDRY, ground 312.00 ft
        const double Ground = 312.0 * Ft;
        const double C172Cg = 3.77 * Ft;
        const double B737Cg = 9.67 * Ft;
        const GroundPlacement.CgSource Sim = GroundPlacement.CgSource.Sim;

        /// <summary>Place a sender standing or flying over its own ground at <paramref name="senderGround"/></summary>
        static GroundPlacement.Result Place(double senderAltitude, double senderGround, double senderCg, double localGround, double localCg,
            double adjustment = 0.0, bool platform = false) =>
            GroundPlacement.Place(senderAltitude, senderGround, senderCg, localGround, localGround - senderGround, localCg, Sim, adjustment, platform);

        [Theory]
        [InlineData(C172Cg)]
        [InlineData(B737Cg)]
        public void At_rest_it_sits_at_the_local_ground_plus_its_own_cg(double cg)
        {
            // the sender flies another model, on a mesh half a metre lower
            var result = Place(Ground - 0.5 + 2.0, Ground - 0.5, 2.0, Ground, cg);

            Assert.Equal(Ground + cg, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.NearGround, result.State);
            Assert.Equal(0.0, result.GearHeight, 9);
            Assert.Equal(1.0, result.Weight, 9);
        }

        [Fact]
        public void The_same_local_model_gets_the_same_ground_height_from_every_sender_at_rest()
        {
            const double localCg = B737Cg;
            const double adjustment = -0.12;
            // an X-Plane sender: its reference point at the height it measured
            double xplane = Place(Ground + 2.1, Ground, 2.1, Ground, localCg, adjustment).Altitude;
            // an MSFS sender flying another model
            double msfs = Place(Ground + C172Cg, Ground, C172Cg, Ground, localCg, adjustment).Altitude;
            // a sender on another mesh, a metre higher
            double otherMesh = Place(Ground + 1.0 + B737Cg, Ground + 1.0, B737Cg, Ground, localCg, adjustment).Altitude;

            Assert.Equal(xplane, msfs, 9);
            Assert.Equal(xplane, otherMesh, 9);
            Assert.Equal(Ground + localCg + adjustment, xplane, 9);
        }

        [Fact]
        public void The_same_model_on_both_sides_stands_where_the_sender_stands_whatever_its_cg_value_says()
        {
            // the model's STATIC CG TO GROUND is 8 cm less than the height it really rests at: both sides read
            // the same wrong value, so it cancels, and the wheels are not pushed into the ground
            const double staticCg = 1.80;
            const double restsAt = 1.88;
            var result = Place(Ground + restsAt, Ground, staticCg, Ground + 0.7, staticCg);

            // to the millimetre: 8 cm up, the correction has begun to fade out
            Assert.Equal(Ground + 0.7 + restsAt, result.Altitude, 2);
        }

        [Theory]
        [InlineData(0.05)] // tail up on the take-off roll
        [InlineData(0.6)]  // just off the runway
        [InlineData(3.0)]  // a helicopter in the hover
        public void The_senders_wheel_height_shows_above_the_local_ground(double wheelHeight)
        {
            // another model, and a local mesh 0.4 m higher
            var result = Place(Ground + C172Cg + wheelHeight, Ground, C172Cg, Ground + 0.4, B737Cg);

            double shownWheelHeight = result.Altitude - (Ground + 0.4) - B737Cg;
            // all of it on the ground; a little less with height, as the correction fades out
            Assert.InRange(shownWheelHeight, wheelHeight * 0.9, wheelHeight);
            Assert.Equal(wheelHeight, result.GearHeight, 9);
        }

        [Fact]
        public void From_the_ground_up_to_the_blend_height_it_climbs_without_a_step()
        {
            // a mesh difference, another model and an adjustment: everything that could make a step
            double previous = double.NaN;
            for (double wheelHeight = 0.0; wheelHeight <= GroundPlacement.BlendHeight + 5.0; wheelHeight += 0.1)
            {
                double altitude = Place(Ground + C172Cg + wheelHeight, Ground, C172Cg, Ground + 2.0, B737Cg, -0.3).Altitude;
                if (double.IsNaN(previous) == false)
                {
                    // 0.1 m of climb shows as about 0.1 m, never as a jump or a sink
                    Assert.InRange(altitude - previous, 0.05, 0.11);
                }
                previous = altitude;
            }
        }

        [Fact]
        public void High_up_it_flies_at_the_senders_altitude_and_the_adjustment_does_not_apply()
        {
            var result = Place(Ground + 300.0, Ground, C172Cg, Ground + 2.0, B737Cg, -0.5);

            Assert.Equal(Ground + 300.0, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.Airborne, result.State);
            Assert.Equal(0.0, result.Weight, 9);
        }

        [Fact]
        public void It_never_goes_below_the_local_ground()
        {
            // the sender's gear is compressed 20 cm below its static height: the shown model stays on its wheels
            var result = Place(Ground + C172Cg - 0.2, Ground, C172Cg, Ground, C172Cg);

            Assert.Equal(Ground + C172Cg, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.Underflow, result.State);
        }

        [Fact]
        public void A_lift_of_a_few_centimetres_is_not_reported_as_underflow()
        {
            var result = Place(Ground + C172Cg - 0.02, Ground, C172Cg, Ground, C172Cg);

            Assert.Equal(Ground + C172Cg, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.NearGround, result.State);
        }

        [Fact]
        public void The_floor_is_the_local_ground_even_when_the_offset_lags_behind_it()
        {
            // the smoothed offset has not caught up with a local ground that rose by 0.3 m
            var result = GroundPlacement.Place(Ground + C172Cg, Ground, C172Cg, Ground + 0.3, 0.0, C172Cg, Sim, 0.0, false);

            Assert.Equal(Ground + 0.3 + C172Cg, result.Altitude, 9);
        }

        [Fact]
        public void A_negative_adjustment_lowers_a_hovering_model_on_the_ground()
        {
            var result = Place(Ground + B737Cg, Ground, B737Cg, Ground, B737Cg, -0.3);

            Assert.Equal(Ground + B737Cg - 0.3, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.NearGround, result.State);
        }

        [Fact]
        public void On_an_elevated_platform_the_senders_altitude_is_kept()
        {
            double deck = Ground + 25.0 + 1.2;
            var result = Place(deck, Ground, 1.2, Ground - 1.0, 1.2, -0.3, platform: true);

            Assert.Equal(deck, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.Platform, result.State);
        }

        [Fact]
        public void A_helicopter_whose_wheels_are_above_its_own_ground_keeps_that_height_above_the_local_ground()
        {
            // on a roof 20 m above terrain that both sides read, the local one a metre lower: not a
            // case for the platform trust, and still it is not pulled down. Between the same height
            // above the ground (20 m) and the same altitude (21 m above the local ground)
            var result = Place(100.0 + 20.0 + 1.2, 100.0, 1.2, 99.0, 1.2);

            Assert.InRange(result.Altitude - 99.0 - 1.2, 20.0, 21.0);
        }

        [Fact]
        public void Without_a_local_ground_the_senders_altitude_is_used()
        {
            var result = GroundPlacement.Place(Ground + 2.0, Ground, 2.0, double.NaN, double.NaN, 2.0, Sim, 0.0, false);

            Assert.Equal(Ground + 2.0, result.Altitude, 9);
            Assert.Equal(GroundPlacement.State.NoElevation, result.State);
        }

        [Fact]
        public void Without_a_local_ground_the_adjustment_still_applies_on_the_ground()
        {
            var result = GroundPlacement.Place(Ground + 2.0, Ground, 2.0, double.NaN, double.NaN, 2.0, Sim, -0.3, false);

            Assert.Equal(Ground + 2.0 - 0.3, result.Altitude, 9);
        }

        [Theory]
        [InlineData(-1.0, 1.0)]
        [InlineData(0.0, 1.0)]
        [InlineData(25.0, 0.5)]
        [InlineData(50.0, 0.0)]
        [InlineData(500.0, 0.0)]
        public void The_correction_fades_out_with_the_wheel_height(double wheelHeight, double weight)
        {
            Assert.Equal(weight, GroundPlacement.Weight(wheelHeight), 9);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(0.0)]
        [InlineData(0.03)]
        public void A_cg_reading_that_has_not_arrived_is_guessed_not_taken_as_zero(double reading)
        {
            double cg = GroundPlacement.CgHeight(reading, "L2J", out GroundPlacement.CgSource source);

            Assert.Equal(GroundPlacement.CgSource.Guess, source);
            Assert.Equal(2.5, cg);
        }

        [Fact]
        public void A_cg_the_sim_reports_is_used()
        {
            double cg = GroundPlacement.CgHeight(B737Cg, "L2J", out GroundPlacement.CgSource source);

            Assert.Equal(GroundPlacement.CgSource.Sim, source);
            Assert.Equal(B737Cg, cg);
        }

        [Theory]
        [InlineData("L1P", 1.5)]
        [InlineData("L2P", 2.0)]
        [InlineData("L2T", 2.0)]
        [InlineData("L2J", 2.5)]
        [InlineData("L4T", 4.0)]
        [InlineData("L4J", 6.0)]
        [InlineData("H1T", 1.5)]
        [InlineData("", 2.5)]
        [InlineData(null, 2.5)]
        [InlineData("LCJ", 2.5)]
        public void The_cg_is_guessed_by_aircraft_class(string classCode, double expected)
        {
            Assert.Equal(expected, GroundPlacement.GuessCgHeight(classCode));
        }
    }
}
