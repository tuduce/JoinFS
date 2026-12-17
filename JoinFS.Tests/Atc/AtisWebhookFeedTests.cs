using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Xunit;

namespace JoinFS.Tests.Atc
{
    /// <summary>The webhook's ATIS body (docs/ATC/atis-plan.md §4.6).</summary>
    public sealed class AtisWebhookFeedTests : IDisposable
    {
        readonly CultureInfo culture = CultureInfo.CurrentCulture;
        readonly AtisWebhookFeed feed = new();

        // the frequency follows the hub's culture, as comsupdate's does
        public AtisWebhookFeedTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        public void Dispose() => CultureInfo.CurrentCulture = culture;

        static AtcAtisEntry Atis(string callsign = "LSZH_ATIS", int khz = 128525, string letter = "B", string text = "ZURICH") =>
            new(callsign, khz, letter, text);

        static IReadOnlyList<AtcAtisEntry> List(params AtcAtisEntry[] entries) => entries;

        const string Empty = "{\"comsupdate\":[]}";

        static string On(string callsign, string com1, string text) =>
            "{\"callsign\":\"" + callsign + "\",\"com1\":\"" + com1 + "\",\"text\":\"" + text + "\",\"online\":true}";

        static string Off(string callsign, string com1, string text) =>
            "{\"callsign\":\"" + callsign + "\",\"com1\":\"" + com1 + "\",\"text\":\"" + text + "\",\"online\":false}";

        static string Body(params string[] entries) => "{\"comsupdate\":[" + string.Join(",", entries) + "]}";

        [Fact]
        public void TheBody_IsExactlyTheContract()
        {
            string body = feed.Tick(0, List(
                Atis(text: "ZURICH INFORMATION BRAVO\nRUNWAY 14 FOR LANDING\nRUNWAYS 16 AND 28 FOR DEPARTURE"),
                Atis("LSZH_D_ATIS", 121800, "", "")), 1);

            Assert.Equal(
                "{\"comsupdate\":[" +
                "{\"callsign\":\"LSZH_ATIS\",\"com1\":\"128.525\"," +
                "\"text\":\"ZURICH INFORMATION BRAVO\\nRUNWAY 14 FOR LANDING\\nRUNWAYS 16 AND 28 FOR DEPARTURE\",\"online\":true}," +
                "{\"callsign\":\"LSZH_D_ATIS\",\"com1\":\"121.800\",\"text\":\"\",\"online\":true}" +
                "]}", body);
        }

        [Theory]
        [InlineData(132005, "132.005")]
        [InlineData(118010, "118.010")]
        [InlineData(136990, "136.990")]
        public void TheFrequency_IsWrittenAsComsupdateWritesIt(int khz, string expected)
        {
            // comsupdate formats the float MHz value of the simulator
            float com = (float)(khz / 1000.0);

            Assert.Equal(expected, WebhookService.FormatFreq(com));
            Assert.Contains("\"com1\":\"" + expected + "\"", feed.Tick(0, List(Atis(khz: khz)), 1));
        }

        [Fact]
        public void TheFrequency_FollowsTheCultureAsComsupdateDoes()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Contains("\"com1\":\"" + WebhookService.FormatFreq(128.525f) + "\"", feed.Tick(0, List(Atis()), 1));
        }

        [Fact]
        public void NothingIsSent_AtStartBeforeTheFirstRepeat()
        {
            Assert.Null(feed.Tick(10, List(), 0));
            Assert.Null(feed.Tick(309.9, List(), 0));
            Assert.Equal(Empty, feed.Tick(310, List(), 0));
        }

        [Fact]
        public void TheList_IsSentWhenItChanges()
        {
            feed.Tick(0, List(), 0);

            Assert.NotNull(feed.Tick(1, List(Atis()), 1));
            Assert.Null(feed.Tick(2, List(Atis()), 1));
            Assert.Contains("\"text\":\"NEW\"", feed.Tick(3, List(Atis(text: "NEW")), 2));
            Assert.Equal(Body(On("LSZH_ATIS", "121.800", "NEW")), feed.Tick(4, List(Atis(khz: 121800, text: "NEW")), 3));
        }

        [Fact]
        public void AVersionThatMoved_WithTheSameBody_SendsNothing()
        {
            feed.Tick(0, List(Atis()), 1);

            Assert.Null(feed.Tick(1, List(Atis()), 2));
            // the letter is not in the body (the text carries it)
            Assert.Null(feed.Tick(2, List(Atis(letter: "C")), 3));
            // a station without a frequency is not listed, so its coming changes nothing
            Assert.Null(feed.Tick(3, List(Atis(), Atis("EDDF_ATIS", 0)), 4));
        }

        [Fact]
        public void AStationThatGoes_IsSentOnceAsOffline()
        {
            feed.Tick(0, List(Atis(), Atis("LSZH_D_ATIS", 121800, "", "D")), 1);

            Assert.Equal(Body(On("LSZH_ATIS", "128.525", "ZURICH"), Off("LSZH_D_ATIS", "121.800", "D")),
                feed.Tick(1, List(Atis()), 2));
            Assert.Null(feed.Tick(2, List(Atis()), 3));
            Assert.Equal(Body(On("LSZH_ATIS", "128.525", "ZURICH")), feed.Tick(301, List(Atis()), 3));
        }

        [Fact]
        public void AStationThatLosesItsFrequency_IsSentAsOffline()
        {
            feed.Tick(0, List(Atis()), 1);

            Assert.Equal(Body(Off("LSZH_ATIS", "128.525", "ZURICH")), feed.Tick(1, List(Atis(khz: 0)), 2));
        }

        [Fact]
        public void TheList_IsRepeatedEvery300SecondsAfterTheLastBody()
        {
            feed.Tick(0, List(), 0);
            string sent = feed.Tick(100, List(Atis()), 1);

            Assert.Null(feed.Tick(399.9, List(Atis()), 1));
            Assert.Equal(sent, feed.Tick(400, List(Atis()), 1));
            Assert.Null(feed.Tick(699.9, List(Atis()), 1));
            Assert.Equal(sent, feed.Tick(700, List(Atis()), 1));
        }

        [Fact]
        public void TheLastAtisGoing_SendsItOffline_ThenTheEmptyListIsRepeated()
        {
            feed.Tick(0, List(Atis()), 1);

            Assert.Equal(Body(Off("LSZH_ATIS", "128.525", "ZURICH")), feed.Tick(1, List(), 2));
            Assert.Null(feed.Tick(2, List(), 2));
            Assert.Equal(Empty, feed.Tick(301, List(), 2));
        }

        [Fact]
        public void OneRequestAtATime_AndOnlyTheLatestBodyWaits()
        {
            var sent = new List<string>();
            var request = new TaskCompletionSource();
            var sender = new LatestBodySender(body =>
            {
                sent.Add(body);
                request = new TaskCompletionSource();
                return request.Task;
            });

            sender.Pump("a");
            sender.Pump("b");
            sender.Pump("c");
            sender.Pump(null);
            Assert.Equal(new[] { "a" }, sent);

            request.SetResult();
            sender.Pump(null);
            sender.Pump(null);
            Assert.Equal(new[] { "a", "c" }, sent);

            request.SetResult();
            sender.Pump(null);
            Assert.Equal(new[] { "a", "c" }, sent);

            sender.Pump("d");
            Assert.Equal(new[] { "a", "c", "d" }, sent);
        }
    }
}
