using JoinFS.Fsd;

namespace JoinFS.Tests.Atc
{
    /// <summary>docs/ATC/atis-plan.md §4.2: one line of an answer to an ATIS query, in either form.</summary>
    public class FsdAtisReplyTests
    {
        static FsdAtisReply? Parse(string text)
        {
            Assert.True(FsdLine.TryParse(text, out FsdLine line));
            return FsdAtisReply.TryParse(line, out FsdAtisReply reply) ? reply : null;
        }

        [Theory]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:A:B", 'A', "B")]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:T:TIME 14:50: RWY 26", 'T', "TIME 14:50: RWY 26")]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:E:5", 'E', "5")]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:V:UseAFV", 'V', "UseAFV")]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:Z:1900", 'Z', "1900")]
        [InlineData("#TMEDDM_ATIS:SERVER:ATIS A B", 'A', "B")]
        [InlineData("#TMEDDM_ATIS:SERVER:ATIS T TIME 14:50: RWY 26", 'T', "TIME 14:50: RWY 26")]
        [InlineData("#TMEDDM_ATIS:SERVER:ATIS E 5", 'E', "5")]
        public void BothForms_AreRead(string text, char type, string value)
        {
            FsdAtisReply reply = Parse(text)!;

            Assert.Equal("EDDM_ATIS", reply.From);
            Assert.Equal("SERVER", reply.To);
            Assert.Equal(type, reply.Type);
            Assert.Equal(value, reply.Value);
        }

        [Theory]
        [InlineData("$CQEDDM_APP:EDDM_ATIS:ATIS")]
        [InlineData("$CREDDM_ATIS:SERVER:CAPS:ATCINFO=1")]
        [InlineData("$CREDDM_ATIS:SERVER:ATIS:X:1")]
        [InlineData("#TMEDDM_ATIS:SERVER:ATIS is closing")]
        [InlineData("#TMEDDM_ATIS:SERVER:hello")]
        public void OtherLines_AreNot(string text) => Assert.Null(Parse(text));
    }
}
