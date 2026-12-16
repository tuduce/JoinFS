using JoinFS.Net;

namespace JoinFS.Tests.Atc
{
    /// <summary>docs/ATC/atis-plan.md stage 1: asking the local ATIS client for its text and collecting the answer.</summary>
    public class AtcGatewayAtisCaptureTests
    {
        const string AsServer = "$CQSERVER:EDDM_ATIS:ATIS";
        const string AsMain = "$CQEDDM_TWR:EDDM_ATIS:ATIS";

        readonly List<string> log = [];
        readonly FakeAtcMesh mesh = new();
        readonly AtcGateway gateway;
        FakeFsdConnection main = null!;
        FakeFsdConnection atis = null!;

        public AtcGatewayAtisCaptureTests() => gateway = new AtcGateway(log.Add, null, mesh);

        FakeFsdConnection LogIn(string callsign)
        {
            var connection = new FakeFsdConnection();
            gateway.OnConnected(connection);
            gateway.OnLine(connection, "#AA" + callsign + ":SERVER:Carla:1234567:token:4:100");
            return connection;
        }

        void Position(FakeFsdConnection connection, string callsign) =>
            gateway.OnLine(connection, "%" + callsign + ":18010:4:50:2:48.35377:11.78609:0");

        /// <summary>Main station and ATIS, both with their first position: the first question is out.</summary>
        void Connect()
        {
            main = LogIn("EDDM_TWR");
            Position(main, "EDDM_TWR");
            atis = LogIn("EDDM_ATIS");
            atis.Clear();
            main.Clear();
            Position(atis, "EDDM_ATIS");
        }

        void Answer(string letter, params string[] lines) => AnswerTo("SERVER", letter, lines);

        void AnswerTo(string to, string letter, params string[] lines)
        {
            foreach (string line in lines) gateway.OnLine(atis, "$CREDDM_ATIS:" + to + ":ATIS:T:" + line);
            gateway.OnLine(atis, "$CREDDM_ATIS:" + to + ":ATIS:A:" + letter);
            gateway.OnLine(atis, "$CREDDM_ATIS:" + to + ":ATIS:E:" + (lines.Length + 2));
        }

        List<string> Questions() => atis.Sent.Where(l => l.EndsWith(":ATIS")).ToList();

        AtcAtisText Published() => Assert.Single(mesh.Atis).Text;

        // ---- the answer

        [Fact]
        public void TheFirstPosition_AsksAsServer_AndTheAnswerIsPublished()
        {
            Connect();
            Assert.Equal([AsServer], Questions());

            // EuroScope's order (stage 0): the letter after the text
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:V:UseAFV");
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:T:EDDM 161450Z 23008KT");
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:T:RWY 26: ILS");
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:Z:1900");
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:A:B");
            Assert.Empty(mesh.Atis);
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:E:6");

            Assert.Equal((1, new AtcAtisText("EDDM_ATIS", "B", "EDDM 161450Z 23008KT\nRWY 26: ILS")), Assert.Single(mesh.Atis));
            Assert.Contains("ATIS EDDM_ATIS: information B, 2 lines", log);
            Assert.Empty(main.Sent);
            Assert.Empty(mesh.Relayed);
        }

        [Fact]
        public void TheTextMessageForm_IsReadToo()
        {
            Connect();

            gateway.OnLine(atis, "#TMEDDM_ATIS:SERVER:ATIS A C");
            gateway.OnLine(atis, "#TMEDDM_ATIS:SERVER:ATIS T TIME 14:50");
            gateway.OnLine(atis, "#TMEDDM_ATIS:SERVER:ATIS E 3");

            Assert.Equal(new AtcAtisText("EDDM_ATIS", "C", "TIME 14:50"), Published());
        }

        [Fact]
        public void WithoutAnEnd_TheAnswerIsCompleteAfter5s()
        {
            Connect();
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:T:ONE");

            gateway.Tick(AtcGateway.AtisAnswerTimeoutMs - 1);
            Assert.Empty(mesh.Atis);
            gateway.Tick(AtcGateway.AtisAnswerTimeoutMs);

            Assert.Equal(new AtcAtisText("EDDM_ATIS", "", "ONE"), Published());
            Assert.Contains("ATIS EDDM_ATIS: no letter, 1 line", log);
            Assert.Equal([AsServer], Questions()); // it answered: no fallback
        }

        [Fact]
        public void TheSameTextAgain_IsNotPublished_AChangedOneIs()
        {
            Connect();
            Answer("B", "ONE");
            gateway.Tick(AtcGateway.AtisPollIntervalMs);
            Answer("B", "ONE");
            Assert.Single(mesh.Atis);

            gateway.Tick(2 * AtcGateway.AtisPollIntervalMs);
            Answer("B", "TWO");

            Assert.Equal(2, mesh.Atis.Count);
            Assert.Equal("TWO", mesh.Atis[1].Text.Text);
        }

        [Fact]
        public void AnAnswerWithoutLetterAndText_IsNoAnswer()
        {
            Connect();

            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:E:1");

            Assert.Empty(mesh.Atis);
        }

        [Fact]
        public void TheTextIsCutAfterTheLastWholeLineThatFits_CountingUtf8Bytes()
        {
            Connect();
            string first = new('é', 300);  // 600 bytes
            string second = new('x', 399); // with the line break: 1,000 in all
            Answer("B", first, second, "y");

            Assert.Equal(first + "\n" + second, Published().Text);
            gateway.Tick(AtcGateway.AtisPollIntervalMs);
            Answer("C", first, second, "y");

            Assert.Single(log, l => l.Contains("cut to 2 lines"));
        }

        [Fact]
        public void ControlCharactersAreRemoved_EvenThoseThatMakeNoFsdLine()
        {
            Connect();

            Answer("B", "RWY\t26", "QNH\u00921011");

            Assert.Equal("RWY26\nQNH1011", Published().Text);
        }

        // ---- the triggers

        [Fact]
        public void OnlyTheFirstPositionAsks()
        {
            Connect();
            Answer("B", "ONE");

            Position(atis, "EDDM_ATIS");

            Assert.Equal([AsServer], Questions());
        }

        [Theory]
        [InlineData("$CQEDDM_ATIS:@94835:NEWATIS:ATIS C:220 at 12 - 29.92")]
        [InlineData("$CQEDDM_ATIS:@94835:NEWINFO:C")]
        public void ANewLetter_AsksAgain_AndIsStillRelayed(string line)
        {
            Connect();
            Answer("B", "ONE");

            gateway.OnLine(atis, line);

            Assert.Equal([AsServer, AsServer], Questions());
            Assert.Equal([("*", line)], mesh.Relayed);
        }

        [Fact]
        public void OnlyOneQuestionAtATime()
        {
            Connect();

            gateway.OnLine(atis, "$CQEDDM_ATIS:@94835:NEWINFO:C");

            Assert.Equal([AsServer], Questions());
        }

        [Fact]
        public void TheAtisIsAskedEvery60s()
        {
            Connect();
            Answer("B", "ONE");

            gateway.Tick(AtcGateway.AtisPollIntervalMs - 1);
            Assert.Single(Questions());
            gateway.Tick(AtcGateway.AtisPollIntervalMs);

            Assert.Equal([AsServer, AsServer], Questions());
        }

        // ---- the fallback

        [Fact]
        public void NoAnswerAsServer_AsksAsTheMainStation_AndKeepsTheAnswerFromIt()
        {
            Connect();

            gateway.Tick(AtcGateway.AtisAnswerTimeoutMs);
            Assert.Equal([AsServer, AsMain], Questions());
            main.Clear();
            AnswerTo("EDDM_TWR", "B", "ONE");

            Assert.Empty(main.Sent);
            Assert.Equal(new AtcAtisText("EDDM_ATIS", "B", "ONE"), Published());
            gateway.Tick(AtcGateway.AtisAnswerTimeoutMs + AtcGateway.AtisPollIntervalMs);
            Assert.Equal(AsMain, Questions().Last()); // the form that answered
        }

        [Fact]
        public void ALateAnswerToServer_IsNotMixedWithTheAnswerToTheMainStation()
        {
            Connect();
            gateway.Tick(AtcGateway.AtisAnswerTimeoutMs);

            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:T:ONE");
            gateway.OnLine(atis, "$CREDDM_ATIS:EDDM_TWR:ATIS:T:ONE");
            gateway.OnLine(atis, "$CREDDM_ATIS:SERVER:ATIS:E:2");

            Assert.Equal("ONE", Published().Text);
        }

        [Fact]
        public void WhenNeitherFormAnswers_ItIsLoggedOnce_AndAskedAgain()
        {
            Connect();

            for (long now = AtcGateway.AtisAnswerTimeoutMs; now <= 200_000; now += 1000) gateway.Tick(now);

            Assert.Single(log, l => l == "EDDM_ATIS does not answer ATIS queries");
            Assert.Equal(4, Questions().Count(q => q == AsServer));
            Assert.Equal(4, Questions().Count(q => q == AsMain));
            Assert.Empty(mesh.Atis);
        }

        [Fact]
        public void OutsideAQuestion_AnAnswerToTheMainStation_IsDeliveredAsBefore()
        {
            Connect();
            Answer("B", "ONE");
            atis.Clear();
            main.Clear();

            gateway.OnLine(main, AsMain);
            gateway.OnLine(atis, "$CREDDM_ATIS:EDDM_TWR:ATIS:A:B");

            Assert.Equal([AsMain], atis.Sent);
            Assert.Equal(["$CREDDM_ATIS:EDDM_TWR:ATIS:A:B"], main.Sent);
        }

        [Fact]
        public void DuringAQuestionAsServer_AnAnswerToTheMainStation_IsDeliveredAsBefore()
        {
            Connect();

            gateway.OnLine(atis, "$CREDDM_ATIS:EDDM_TWR:ATIS:A:B");

            Assert.Equal(["$CREDDM_ATIS:EDDM_TWR:ATIS:A:B"], main.Sent);
        }

        // ---- an ATIS logged in alone

        [Fact]
        public void AnAtisLoggedInAlone_IsSlot0_WithNoFallback()
        {
            atis = LogIn("EDDM_ATIS");
            Position(atis, "EDDM_ATIS");
            Answer("B", "ONE");
            Assert.Equal(0, Assert.Single(mesh.Atis).Slot);

            var alone = new AtcGateway(log.Add, null, mesh);
            var silent = new FakeFsdConnection();
            alone.OnConnected(silent);
            alone.OnLine(silent, "#AAEDDF_ATIS:SERVER:Carla:1234567:token:4:100");
            alone.OnLine(silent, "%EDDF_ATIS:18010:4:50:2:48.35377:11.78609:0");
            alone.Tick(AtcGateway.AtisAnswerTimeoutMs);

            Assert.Single(silent.Sent, l => l.EndsWith(":ATIS"));
            Assert.Contains("EDDF_ATIS does not answer ATIS queries", log);
        }

        [Fact]
        public void AMainStationThatIsNoAtis_IsNotAsked()
        {
            main = LogIn("EDDM_TWR");
            Position(main, "EDDM_TWR");
            gateway.Tick(AtcGateway.AtisPollIntervalMs);

            Assert.DoesNotContain(main.Sent, l => l.EndsWith(":ATIS"));
        }
    }
}
