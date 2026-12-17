using System.Linq;
using Xunit;

namespace JoinFS.Tests
{
    public class AtisQueryTests
    {
        static AtcAtisEntry Entry(string callsign) => new(callsign, 128525, "A", "text");

        static readonly AtcAtisEntry[] Session =
        {
            Entry("EDDF_ATIS"), Entry("LSZH_ARR_ATIS"), Entry("LSZH_ATIS"), Entry("LSZH_DEP_ATIS"), Entry("LSZHX_ATIS"),
        };

        static string[] Found(string argument) => AtisQuery.Find(Session, argument).Select(e => e.Callsign).ToArray();

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData(null)]
        public void NoArgument_IsEveryStation(string argument) =>
            Assert.Equal(Session.Select(e => e.Callsign), Found(argument));

        [Theory]
        [InlineData("LSZH")]
        [InlineData("lszh")]
        [InlineData("  Lszh ")]
        public void AnAirport_IsItsAtisDepartureAndArrival(string argument) =>
            Assert.Equal(new[] { "LSZH_ARR_ATIS", "LSZH_ATIS", "LSZH_DEP_ATIS" }, Found(argument));

        [Theory]
        [InlineData("LSZH_ATIS")]
        [InlineData(" lszh_atis ")]
        public void ACallsign_IsThatStationOnly(string argument) =>
            Assert.Equal(new[] { "LSZH_ATIS" }, Found(argument));

        [Theory]
        [InlineData("EDDM")]
        [InlineData("LSZ")]
        [InlineData("LSZH_TWR")]
        [InlineData("LSZH_")]
        [InlineData("LSZH EDDF")]
        public void NoMatch_IsEmpty(string argument) => Assert.Empty(Found(argument));

        [Fact]
        public void TheArgumentTellsAirportFromCallsign()
        {
            Assert.True(AtisQuery.IsAirport(AtisQuery.Normalize(" lszh ")));
            Assert.False(AtisQuery.IsAirport(AtisQuery.Normalize("lszh_atis")));
        }

        [Fact]
        public void Lines_LeaveOutBlankOnes() =>
            Assert.Equal(new[] { "one", "  two" }, AtisQuery.Lines("\none\n\n   \n  two\n"));

        [Fact]
        public void Lines_LoseFormatCharactersAndSeparators() =>
            // U+202E turns the text around, U+200B and U+FEFF are not seen, U+2028 breaks a line, U+E0041 is a tag outside the BMP
            Assert.Equal(new[] { "QNH 1013", "ok 😀" },
                AtisQuery.Lines("QNH \u202E10\u200B13\uFEFF\n\u200F\nok\u2028 \U000E0041😀"));

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public void Lines_OfNoText_AreNone(string text) => Assert.Empty(AtisQuery.Lines(text));
    }
}
