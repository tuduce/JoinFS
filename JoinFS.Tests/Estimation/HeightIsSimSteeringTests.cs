using JoinFS.Estimation;

namespace JoinFS.Tests.Estimation
{
    /// <summary>
    /// While the simulator places an object on the ground itself ("SIM ON GROUND"), the steering leaves the
    /// height, pitch and bank to it. Steering the height as well made FSLTL substitutes bounce at LOWI: the
    /// simulator pushed the model onto its contact points, the law reset it to the target height 0.2 m away.
    /// </summary>
    public class HeightIsSimSteeringTests
    {
        const double MetresPerRadian = 6371009.0;

        /// <summary>The FS2020/FS2024 law: attitude every frame, 0.2 m ground altitude limit</summary>
        static readonly ClassicSteering Law = new(setAttitudeEveryFrame: true, groundAltitudeLimit: 0.2);

        /// <summary>A target on the ground and the object <paramref name="above"/> metres over it, <paramref name="east"/> metres to the east, reported on the ground</summary>
        static SteeringCommand SteerFor(double above, double east, bool heightIsSim, double simPitch = 0.0)
        {
            var net = new Sim.Pos(new Vector(0.1 + east / (MetresPerRadian * Math.Cos(0.8)), 600.0, 0.8), new Vector(0.02, 1.0, 0.0), 597.0, 1);
            var sim = new Sim.Pos(new Vector(0.1, 600.0 + above, 0.8), new Vector(simPitch, 1.0, 0.0), 597.0, 1);
            var state = new KinematicState(net, new Sim.Vel(new Vector(0.0, 0.0, 0.0), new Vector(0.0, 0.0, 0.0), new Vector(0.0, 0.0, 0.0)));
            return Law.Steer(state, state, sim, 0.0, heightIsSim);
        }

        [Fact]
        public void WhenTheSimOwnsTheHeight_AHeightErrorDoesNotReset()
        {
            SteeringCommand command = SteerFor(above: 0.5, east: 0.0, heightIsSim: true);
            Assert.Null(command.ResetTo);
        }

        [Fact]
        public void WhenTheSimOwnsTheHeight_ThereIsNoVerticalVelocity()
        {
            SteeringCommand command = SteerFor(above: 0.5, east: 0.0, heightIsSim: true);
            Assert.Equal(0.0, command.Velocity.velocityY, 1e-9);
        }

        [Fact]
        public void WhenTheSimOwnsTheHeight_PitchAndBankStayTheSims()
        {
            SteeringCommand command = SteerFor(above: 0.5, east: 0.0, heightIsSim: true, simPitch: 0.1);
            Assert.NotNull(command.Attitude);
            Assert.Equal(0.1, command.Attitude.x, 1e-9);
            Assert.Equal(1.0, command.Attitude.y, 1e-9);
            Assert.Equal(0.0, command.Attitude.z, 1e-9);
        }

        [Fact]
        public void WhenTheSimOwnsTheHeight_AFarHorizontalErrorStillResets()
        {
            SteeringCommand command = SteerFor(above: 0.5, east: 60.0, heightIsSim: true);
            Assert.NotNull(command.ResetTo);
        }

        [Fact]
        public void WhenTheSimOwnsTheHeight_TheHorizontalPositionIsStillSteered()
        {
            SteeringCommand command = SteerFor(above: 0.0, east: 3.0, heightIsSim: true);
            var v = command.Velocity;
            Assert.True(Math.Sqrt(v.velocityX * v.velocityX + v.velocityZ * v.velocityZ) > 1.0);
        }

        [Fact]
        public void WithoutTheFlag_TheGroundAltitudeLimitStillResets()
        {
            // unchanged behaviour: on the ground a height error over 0.2 m resets (FS2020/FS2024)
            SteeringCommand command = SteerFor(above: 0.5, east: 0.0, heightIsSim: false);
            Assert.NotNull(command.ResetTo);
            // and the four-argument call is the same as passing false
            var net = new Sim.Pos(new Vector(0.1, 600.0, 0.8), new Vector(0.0, 1.0, 0.0), 597.0, 1);
            var sim = new Sim.Pos(new Vector(0.1, 600.5, 0.8), new Vector(0.0, 1.0, 0.0), 597.0, 1);
            var state = new KinematicState(net, new Sim.Vel(new Vector(0.0, 0.0, 0.0), new Vector(0.0, 0.0, 0.0), new Vector(0.0, 0.0, 0.0)));
            Assert.NotNull(Law.Steer(state, state, sim, 0.0).ResetTo);
        }
    }
}
