using System;
using Xunit;

namespace JoinFS.Tests
{
    /// <summary>
    /// Near the ground the shown model's wheels follow the sender's wheels, whatever its size. Values from
    /// the LOWI recording of 2026-12-13: a TBM 930 (CG 1.19 m) on ground 577.3 m, shown as an A388 (CG 6 m)
    /// or the other way round.
    /// </summary>
    public class WheelHeightMatchTests
    {
        const double TbmCg = 1.19;
        const double A388Cg = 6.0;
        const double SenderGround = 577.30;
        // the local mesh is 0.4 m higher than the sender's
        const double LocalGround = 577.70;

        static double Match(double senderAgl, double senderCg, double shownCg, double airborne = double.NaN) =>
            GroundPlacement.MatchWheelHeight(double.IsNaN(airborne) ? SenderGround + senderAgl + (LocalGround - SenderGround) : airborne,
                SenderGround + senderAgl, SenderGround, senderCg, LocalGround, shownCg);

        [Fact]
        public void LargeShownForSmall_TouchesDownWithTheSender()
        {
            // TBM touchdown at 257.3 s: AGL 1.24 m, its wheels 0.05 m up - the A388's wheels too
            Assert.Equal(LocalGround + A388Cg + 0.05, Match(1.24, TbmCg, A388Cg), 3);
        }

        [Fact]
        public void LargeShownForSmall_IsStillUpWhileTheSenderIsUp()
        {
            // 250 s: TBM AGL 6.31 m, wheels 5.12 m up. Without the match the A388 sat on its floor (wheels on the runway)
            double altitude = Match(6.31, TbmCg, A388Cg);
            Assert.Equal(LocalGround + A388Cg + 5.12, altitude, 3);
            Assert.True(altitude - (LocalGround + A388Cg) > 5.0);
        }

        [Fact]
        public void SmallShownForLarge_DoesNotFloatAtTouchdown()
        {
            // an A388 sender at touchdown: AGL = its CG, wheels on the runway - the TBM's wheels too, not 4.8 m up
            Assert.Equal(LocalGround + TbmCg, Match(A388Cg, A388Cg, TbmCg), 3);
        }

        [Fact]
        public void SameSize_ChangesOnlyTheMeshAndCgDifference()
        {
            // a sender and a shown model with the same CG: the sender's altitude moved onto the local ground
            Assert.Equal(LocalGround + 10.0, Match(10.0, TbmCg, TbmCg), 3);
        }

        [Fact]
        public void WheelHeightIsNeverBelowZero_SoAFloatDraftDoesNotDipTheShownModel()
        {
            // a float plane on the water: its CG 0.3 m lower than at rest on land
            Assert.Equal(LocalGround + A388Cg, Match(TbmCg - 0.3, TbmCg, A388Cg), 3);
        }

        [Fact]
        public void HighUp_TheSendersAltitudeIsUsed()
        {
            double airborne = SenderGround + 300.0;
            Assert.Equal(airborne, Match(300.0, TbmCg, A388Cg, airborne), 6);
        }

        [Fact]
        public void BetweenFullAndNone_ItFadesOver()
        {
            // wheel height 100 m: halfway between 50 m and 150 m
            double senderAgl = 100.0 + TbmCg;
            double airborne = SenderGround + senderAgl;
            double matched = LocalGround + A388Cg + 100.0;
            Assert.Equal(0.5 * matched + 0.5 * airborne, Match(senderAgl, TbmCg, A388Cg, airborne), 6);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(0.0)]
        [InlineData(25.0)]
        public void WithoutAPlausibleSenderCg_TheAirborneAltitudeIsKept(double senderCg)
        {
            double airborne = SenderGround + 5.0;
            Assert.Equal(airborne, Match(5.0, senderCg, A388Cg, airborne), 6);
        }

        [Fact]
        public void WithoutTheLocalGround_TheAirborneAltitudeIsKept()
        {
            double airborne = SenderGround + 5.0;
            Assert.Equal(airborne, GroundPlacement.MatchWheelHeight(airborne, airborne, SenderGround, TbmCg, double.NaN, A388Cg), 6);
        }
    }
}
