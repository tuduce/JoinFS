using System;
using System.Collections.Generic;

namespace JoinFS
{
    public partial class VariableMgr
    {
        /// <summary>
        /// Values JoinFS wrote to the simulator and has not read back yet. A read that returns
        /// one of them is our own echo, not a change made in the simulator, so it must not start
        /// a hold; and a network update repeating the latest write while it is still on its way
        /// must not be written again (a toggle event sent twice flips the switch back). A value the
        /// simulator ignores is written <see cref="MAX_ATTEMPTS"/> times, then left alone until the
        /// network asks for another one: each write of an ignored value can make the object jerk.
        /// </summary>
        public sealed class PendingWrites<T>
        {
            /// <summary>
            /// How long a write waits for its echo. A value the simulator does not take (or changes)
            /// is written again after this, as long as the network still asks for it.
            /// </summary>
            public const double TIMEOUT = 2.0;

            /// <summary>
            /// Most writes of one value without an echo. A simulator that does not take a value after
            /// this many writes is ignoring it (the variable is not settable on this object).
            /// </summary>
            public const int MAX_ATTEMPTS = 3;

            /// <summary>
            /// Most writes remembered per variable (a lever moving on the sender gives one per update)
            /// </summary>
            const int MAX_WRITES = 16;

            readonly Dictionary<uint, List<(T value, double expiry)>> writes = [];

            /// <summary>
            /// Per variable: the value written last and how many times in a row without an echo
            /// </summary>
            readonly Dictionary<uint, (T value, int count)> attempts = [];

            readonly Func<uint, T, T, bool> match;
            readonly Action<uint, T> givenUp;

            /// <param name="match">Whether two values of a variable count as the same</param>
            /// <param name="givenUp">Told once when a value is no longer written (for the log)</param>
            public PendingWrites(Func<uint, T, T, bool> match, Action<uint, T> givenUp = null)
            {
                this.match = match;
                this.givenUp = givenUp;
            }

            /// <summary>
            /// Should this value, which the network asks for, be written to the simulator now: it is
            /// not on its way already, and the simulator has not ignored it <see cref="MAX_ATTEMPTS"/> times
            /// </summary>
            public bool Due(uint vuid, T value, double now)
            {
                if (InFlight(vuid, value, now)) return false;
                if (attempts.TryGetValue(vuid, out var attempt) && attempt.count >= MAX_ATTEMPTS && match(vuid, attempt.value, value))
                {
                    if (attempt.count == MAX_ATTEMPTS)
                    {
                        // count past the limit, so the log hears of it once
                        attempts[vuid] = (attempt.value, attempt.count + 1);
                        givenUp?.Invoke(vuid, value);
                    }
                    return false;
                }
                return true;
            }

            /// <summary>
            /// We wrote this value to the simulator
            /// </summary>
            public void Written(uint vuid, T value, double now)
            {
                if (writes.TryGetValue(vuid, out var list) == false)
                {
                    writes[vuid] = list = [];
                }
                list.RemoveAll(write => write.expiry < now);
                if (list.Count >= MAX_WRITES) list.RemoveAt(0);
                list.Add((value, now + TIMEOUT));

                // the same value again means the earlier writes of it got no echo
                attempts[vuid] = attempts.TryGetValue(vuid, out var attempt) && match(vuid, attempt.value, value) ? (value, attempt.count + 1) : (value, 1);
            }

            /// <summary>
            /// Is our latest write to this variable this value, and still on its way to the simulator
            /// </summary>
            public bool InFlight(uint vuid, T value, double now)
            {
                if (writes.TryGetValue(vuid, out var list) == false || list.Count == 0)
                {
                    return false;
                }
                var latest = list[^1];
                if (latest.expiry < now)
                {
                    // no echo in time: let the network write it again
                    writes.Remove(vuid);
                    return false;
                }
                return match(vuid, latest.value, value);
            }

            /// <summary>
            /// Is this read the echo of one of our writes. An echo ends that write and the ones before it.
            /// </summary>
            public bool IsEcho(uint vuid, T value)
            {
                // the simulator holds the value we kept writing (even after we stopped): it took it
                if (attempts.TryGetValue(vuid, out var attempt) && match(vuid, attempt.value, value))
                {
                    attempts.Remove(vuid);
                }
                if (writes.TryGetValue(vuid, out var list))
                {
                    for (int index = list.Count - 1; index >= 0; index--)
                    {
                        if (match(vuid, list[index].value, value))
                        {
                            list.RemoveRange(0, index + 1);
                            if (list.Count == 0) writes.Remove(vuid);
                            return true;
                        }
                    }
                }
                return false;
            }
        }
    }
}
