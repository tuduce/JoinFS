using System;
using System.Linq;
using System.Text;
using JoinFS.Fsd;

namespace JoinFS
{
    /// <summary>
    /// Asks this instance's ATIS client for its letter and text and collects the answer (docs/ATC/atis-plan.md §4.2). One per
    /// ATIS connection, driven by <see cref="AtcGateway"/> on the app thread; time is the caller's.
    /// </summary>
    sealed class AtcAtisCapture
    {
        const string Server = "SERVER";

        readonly string callsign;
        readonly string mainCallsign;
        readonly Action<string> send;
        readonly Action<string> log;
        readonly Action<AtcAtisText> changed;

        /// <summary>Who the open question is from; null: none is open.</summary>
        string askedAs;
        /// <summary>The asker that was answered, used from then on; null: none yet.</summary>
        string answersAs;
        /// <summary>To whom the lines of the open answer go; null: none came.</summary>
        string answerTo;
        long deadlineMs;
        long nextPollMs = long.MinValue;

        string letter = "";
        readonly StringBuilder text = new StringBuilder();
        int lines;
        int textBytes;
        bool cut;

        bool cutLogged;
        bool silentLogged;
        AtcAtisText last;

        /// <param name="callsign">The ATIS station.</param>
        /// <param name="mainCallsign">The main station to ask as when <c>SERVER</c> gets no answer; null for an ATIS logged in alone.</param>
        /// <param name="send">Writes a line to the ATIS connection.</param>
        /// <param name="changed">The letter or the text is not what it was.</param>
        public AtcAtisCapture(string callsign, string mainCallsign, Action<string> send, Action<string> log, Action<AtcAtisText> changed)
        {
            this.callsign = callsign;
            this.mainCallsign = mainCallsign;
            this.send = send;
            this.log = log;
            this.changed = changed;
        }

        /// <summary>A reason to ask. Dropped while a question is open.</summary>
        public void Ask(long nowMs)
        {
            if (askedAs != null) return;
            nextPollMs = nowMs + AtcGateway.AtisPollIntervalMs;
            Question(answersAs ?? Server, nowMs);
        }

        /// <summary>The 5 s of the open question and the 60 s poll; the first call asks, if nothing has.</summary>
        public void Tick(long nowMs)
        {
            if (askedAs != null && nowMs >= deadlineMs) TimedOut(nowMs);
            if (nowMs >= nextPollMs) Ask(nowMs);
        }

        /// <summary>
        /// A line of the ATIS client. True when it is part of the answer to the open question: it then goes nowhere else.
        /// </summary>
        public bool Collect(FsdLine line)
        {
            if (askedAs == null || !FsdAtisReply.TryParse(line, out FsdAtisReply reply)) return false;
            if (reply.From != callsign || (reply.To != Server && reply.To != askedAs)) return false;

            // a late answer to the question as SERVER and the answer to the one as the main station are not mixed
            answerTo ??= reply.To;
            if (reply.To != answerTo) return true;
            answersAs = answerTo;

            switch (reply.Type)
            {
                case 'A':
                    string said = reply.Value.Trim();
                    letter = said.Length == 1 && said[0] >= 'A' && said[0] <= 'Z' ? said : "";
                    break;
                case 'T':
                    Add(reply.Value);
                    break;
                case 'E':
                    Complete();
                    break;
            }
            return true;
        }

        void Question(string asker, long nowMs)
        {
            askedAs = asker;
            answerTo = null;
            deadlineMs = nowMs + AtcGateway.AtisAnswerTimeoutMs;
            letter = "";
            text.Clear();
            lines = 0;
            textBytes = 0;
            cut = false;
            send(FsdQuery.Query(asker, callsign, "ATIS").ToLine().ToString());
        }

        void TimedOut(long nowMs)
        {
            // an answer without its end is taken as it is
            if (answerTo != null)
            {
                Complete();
                return;
            }
            if (answersAs == null && askedAs == Server && mainCallsign != null)
            {
                Question(mainCallsign, nowMs);
                return;
            }
            askedAs = null;
            if (answersAs == null && !silentLogged)
            {
                silentLogged = true;
                log(callsign + " does not answer ATIS queries");
            }
        }

        /// <summary>A line of the text. The first that does not fit ends it: whole lines only (D8).</summary>
        void Add(string value)
        {
            string clean = value.Any(char.IsControl) ? new string(value.Where(c => !char.IsControl(c)).ToArray()) : value;
            int size = Encoding.UTF8.GetByteCount(clean) + (lines > 0 ? 1 : 0);
            cut |= textBytes + size > AtcGateway.MaxAtisTextBytes;
            if (cut) return;
            if (lines > 0) text.Append('\n');
            text.Append(clean);
            textBytes += size;
            lines++;
        }

        void Complete()
        {
            askedAs = null;
            string count = lines + (lines == 1 ? " line" : " lines");
            if (cut && !cutLogged)
            {
                cutLogged = true;
                log("ATIS " + callsign + ": the text is over " + AtcGateway.MaxAtisTextBytes + " bytes, cut to " + count);
            }
            // no letter and no line is no answer
            if (letter.Length == 0 && text.Length == 0) return;

            var result = new AtcAtisText(callsign, letter, text.ToString());
            if (result == last) return;
            last = result;
            changed(result);
            log("ATIS " + callsign + ": " + (letter.Length > 0 ? "information " + letter : "no letter") + ", " + count);
        }
    }
}
