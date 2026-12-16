using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace JoinFS
{
    /// <summary>
    /// The <c>atisupdate</c> body of the webhook (docs/ATC/atis-plan.md §4.6): the complete list of the session's ATIS
    /// stations, and when to send it. The format is a contract with the TeamSpeak tool: a test pins it byte for byte.
    /// Plain code; <c>WebhookService</c> calls it on the app thread and does the sending.
    /// </summary>
    sealed class AtisWebhookFeed
    {
        /// <summary>After this long without a body, the list is sent again.</summary>
        public const double RepeatS = 300.0;

        int version = -1;
        // a hub that has just started and knows no ATIS has nothing to say before its first repeat
        string last = Serialize(Array.Empty<AtcAtisEntry>());
        double? nextRepeat;

        /// <summary>The body to send now, or null.</summary>
        public string Tick(double nowSeconds, IReadOnlyList<AtcAtisEntry> atis, int atisVersion)
        {
            nextRepeat ??= nowSeconds + RepeatS;
            bool repeat = nowSeconds >= nextRepeat;
            if (!repeat && atisVersion == version) return null;
            version = atisVersion;

            string body = Serialize(atis);
            if (!repeat && body == last) return null;
            last = body;
            nextRepeat = nowSeconds + RepeatS;
            return body;
        }

        static string Serialize(IReadOnlyList<AtcAtisEntry> atis) => JsonConvert.SerializeObject(new
        {
            atisupdate = atis.Where(entry => entry.FrequencyKhz != 0).Select(entry => new
            {
                callsign = entry.Callsign,
                // the formatter of comsupdate, so a pilot tuned to the ATIS and the ATIS give the same text
                frequency = WebhookService.FormatFreq(entry.FrequencyKhz / 1000f),
                letter = entry.Letter,
                text = entry.Text
            })
        });
    }

    /// <summary>
    /// Sends one body at a time, so bodies arrive in order. A body posted while a request is under way waits for its end,
    /// and only the latest one waits. All calls come from one thread.
    /// </summary>
    sealed class LatestBodySender
    {
        readonly Func<string, Task> send;
        Task underWay = Task.CompletedTask;
        string pending;

        /// <param name="send">Starts a request and returns at once.</param>
        public LatestBodySender(Func<string, Task> send) => this.send = send;

        /// <summary>Call regularly: with the new body, or with null to send the waiting one once the request has ended.</summary>
        public void Pump(string body)
        {
            pending = body ?? pending;
            if (pending == null || !underWay.IsCompleted) return;
            underWay = send(pending);
            pending = null;
        }
    }
}
