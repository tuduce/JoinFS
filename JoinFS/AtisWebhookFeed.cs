using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace JoinFS
{
    /// <summary>
    /// The ATIS body of the webhook (docs/ATC/atis-plan.md §4.6): a <c>comsupdate</c> that lists every ATIS station of the
    /// session with <c>"online": true</c>, and the stations gone since the last body with <c>"online": false</c>; and when to
    /// send it. The format is a contract with the TeamSpeak tool: a test pins it byte for byte.
    /// Plain code; <c>WebhookService</c> calls it on the app thread and does the sending.
    /// </summary>
    sealed class AtisWebhookFeed
    {
        /// <summary>After this long without a body, the list is sent again.</summary>
        public const double RepeatS = 300.0;

        sealed record Station(string Callsign, string Com1, string Text);

        int version = -1;
        // the stations of the last body that were online; a hub that has just started and knows no ATIS has nothing to say
        // before its first repeat
        IReadOnlyList<Station> last = [];
        double? nextRepeat;

        /// <summary>The body to send now, or null.</summary>
        public string Tick(double nowSeconds, IReadOnlyList<AtcAtisEntry> atis, int atisVersion)
        {
            nextRepeat ??= nowSeconds + RepeatS;
            bool repeat = nowSeconds >= nextRepeat;
            if (!repeat && atisVersion == version) return null;
            version = atisVersion;

            // the formatter of comsupdate, so a pilot tuned to the ATIS and the ATIS give the same text
            List<Station> online = atis.Where(entry => entry.FrequencyKhz != 0)
                .Select(entry => new Station(entry.Callsign, WebhookService.FormatFreq(entry.FrequencyKhz / 1000f), entry.Text))
                .ToList();
            if (!repeat && online.SequenceEqual(last)) return null;

            // gone: no longer listed, or listed without a frequency; sent once, as last sent
            var gone = last.Where(station => !online.Any(o => o.Callsign == station.Callsign));
            string body = JsonConvert.SerializeObject(new
            {
                comsupdate = online.Select(station => Entry(station, true)).Concat(gone.Select(station => Entry(station, false)))
            });
            last = online;
            nextRepeat = nowSeconds + RepeatS;
            return body;
        }

        static object Entry(Station station, bool online) => new
        {
            callsign = station.Callsign,
            com1 = station.Com1,
            text = station.Text,
            online
        };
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
