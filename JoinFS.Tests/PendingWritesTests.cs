using Xunit;
using Pending = JoinFS.VariableMgr.PendingWrites<int>;

namespace JoinFS.Tests
{
    /// <summary>
    /// A write to the simulator waits for its echo: the echo must not count as a change made in
    /// the simulator, and the same value must not be written twice while it is on its way.
    /// </summary>
    public class PendingWritesTests
    {
        const uint Vuid = 42;

        static Pending Create() => new((vuid, a, b) => a == b);

        [Fact]
        public void LatestWrite_IsInFlight_UntilTimeout()
        {
            Pending pending = Create();
            pending.Written(Vuid, 1, 10.0);

            Assert.True(pending.InFlight(Vuid, 1, 10.5));
            Assert.False(pending.InFlight(Vuid, 1, 10.0 + Pending.TIMEOUT + 0.1));
        }

        [Fact]
        public void DifferentValue_IsNotInFlight()
        {
            Pending pending = Create();
            pending.Written(Vuid, 1, 10.0);

            Assert.False(pending.InFlight(Vuid, 0, 10.5));
        }

        [Fact]
        public void Echo_IsRecognisedOnce_AndEndsTheWrite()
        {
            Pending pending = Create();
            pending.Written(Vuid, 1, 10.0);

            Assert.True(pending.IsEcho(Vuid, 1));
            Assert.False(pending.IsEcho(Vuid, 1));
            Assert.False(pending.InFlight(Vuid, 1, 10.5));
        }

        [Fact]
        public void OtherValue_IsNotAnEcho()
        {
            Pending pending = Create();
            pending.Written(Vuid, 1, 10.0);

            Assert.False(pending.IsEcho(Vuid, 7));
            Assert.True(pending.InFlight(Vuid, 1, 10.5));
        }

        [Fact]
        public void MovingLever_EchoOfAnEarlierWrite_KeepsTheLaterOnesPending()
        {
            Pending pending = Create();
            pending.Written(Vuid, 10, 10.0);
            pending.Written(Vuid, 20, 10.2);
            pending.Written(Vuid, 30, 10.4);

            Assert.True(pending.IsEcho(Vuid, 20));
            Assert.False(pending.IsEcho(Vuid, 10));
            Assert.True(pending.InFlight(Vuid, 30, 10.5));
            Assert.True(pending.IsEcho(Vuid, 30));
        }

        [Fact]
        public void OnlyTheLatestWrite_IsInFlight()
        {
            // the network went back to an earlier value: the sim will end on the latest write, so write again
            Pending pending = Create();
            pending.Written(Vuid, 10, 10.0);
            pending.Written(Vuid, 20, 10.2);

            Assert.False(pending.InFlight(Vuid, 10, 10.3));
        }

        [Fact]
        public void LateEcho_StillCounts()
        {
            Pending pending = Create();
            pending.Written(Vuid, 1, 10.0);

            Assert.True(pending.IsEcho(Vuid, 1));
        }

        /// <summary>
        /// Write the value whenever it is due, as the variable set does, every half second for this long
        /// </summary>
        static int WriteWhileDue(Pending pending, int value, double from, double seconds)
        {
            int writes = 0;
            for (double now = from; now < from + seconds; now += 0.5)
            {
                if (pending.Due(Vuid, value, now))
                {
                    pending.Written(Vuid, value, now);
                    writes++;
                }
            }
            return writes;
        }

        [Fact]
        public void IgnoredValue_IsWrittenMaxAttemptsTimes_ThenLeftAlone()
        {
            int givenUp = 0;
            Pending pending = new((vuid, a, b) => a == b, (vuid, value) => givenUp++);

            Assert.Equal(Pending.MAX_ATTEMPTS, WriteWhileDue(pending, 1, 10.0, 60.0));
            Assert.Equal(1, givenUp);
        }

        [Fact]
        public void IgnoredValue_AnotherValue_IsWrittenAgain()
        {
            Pending pending = Create();
            WriteWhileDue(pending, 1, 10.0, 60.0);

            Assert.True(pending.Due(Vuid, 0, 70.0));
        }

        [Fact]
        public void Echo_ResetsTheAttempts()
        {
            // a value the simulator takes, again and again (a switch flicked back and forth on the sender)
            Pending pending = Create();
            for (int round = 0; round < Pending.MAX_ATTEMPTS + 2; round++)
            {
                double now = 10.0 + round * 10.0;
                Assert.True(pending.Due(Vuid, 1, now));
                pending.Written(Vuid, 1, now);
                Assert.True(pending.IsEcho(Vuid, 1));
            }
        }

        [Fact]
        public void IgnoredValue_TakenLate_IsWrittenAgainWhenAskedLater()
        {
            // the simulator ends up holding the value: whatever changes it next, we may write it again
            Pending pending = Create();
            WriteWhileDue(pending, 1, 10.0, 60.0);

            Assert.False(pending.IsEcho(Vuid, 1));
            Assert.True(pending.Due(Vuid, 1, 80.0));
        }

        [Fact]
        public void MovingLever_IsNeverGivenUp()
        {
            Pending pending = Create();
            for (int step = 0; step < 20; step++)
            {
                double now = 10.0 + step * 3.0;
                Assert.True(pending.Due(Vuid, step, now));
                pending.Written(Vuid, step, now);
            }
        }
    }
}