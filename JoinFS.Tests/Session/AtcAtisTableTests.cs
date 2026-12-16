using System.Text;
using JoinFS.Fsd;
using JoinFS.Net;

namespace JoinFS.Tests.Session
{
    /// <summary>docs/ATC/atis-plan.md stage 3: the ATIS table of <see cref="AtcSession"/>, with <see cref="SessionRig"/>.</summary>
    public class AtcAtisTableTests
    {
        // the rig's own node is 1.2.3.4; of two nodes that claim one callsign the lower id keeps it
        static readonly NodeId Lower = NodeId.FromLegacy(0x01020301, 6112, 4);
        static readonly NodeId Higher = NodeId.FromLegacy(0x0A000001, 6112, 4);
        static readonly NodeId Third = NodeId.FromLegacy(0x0B000001, 6112, 4);

        const string Callsign = "EDDM_ATIS";

        readonly SessionRig rig = new();

        static AtcStationInfo Local(string callsign = Callsign, int khz = 128_525, bool positionKnown = true) =>
            new(callsign, "Ben", 4, FsdFacility.Tower, 50, khz, 48.35377, 11.78609, positionKnown);

        static AtcAtisText LocalText(string letter = "B", string text = "EDDM 161450Z\nRWY 26", string callsign = Callsign) =>
            new(callsign, letter, text);

        static AtcStation Station(string callsign = Callsign, int slot = 1, bool online = true, uint khz = 128_525) => new()
        {
            Slot = (byte)slot, Online = online, Facility = 4, Rating = 5, Visibility = 0, Frequency = khz,
            Latitude = 48.1, Longitude = 11.5, Callsign = callsign, Name = "Ben",
        };

        static AtcAtis Atis(char letter = 'B', string text = "RWY 26", string callsign = Callsign, int slot = 1) =>
            new() { Slot = (byte)slot, Letter = (byte)letter, Callsign = callsign, Text = text };

        void Member(NodeId node)
        {
            rig.Stations.OnPeerJoined(node);
            rig.Stations.OnPeerEstablished(node);
        }

        void Receive(NodeId from, AtcStation message)
        {
            rig.Stations.Handle(SessionRig.From(from), message);
            rig.Stations.DoWork();
        }

        void Receive(NodeId from, AtcAtis message)
        {
            rig.Stations.Handle(SessionRig.From(from), message);
            rig.Stations.DoWork();
        }

        /// <summary>Ben's node, a member, with his ATIS on and its text held.</summary>
        void BensAtis()
        {
            Member(Higher);
            Receive(Higher, Station());
            Receive(Higher, Atis());
        }

        void Advance(double seconds)
        {
            rig.Clock.Advance(seconds);
            rig.Stations.DoWork();
        }

        AtcAtisEntry Shown() => Assert.Single(rig.Stations.Atis);

        IEnumerable<string> AtisLog() => rig.Log.Events.Where(e => e.StartsWith("ATIS "));

        // ---- sending

        [Fact]
        public void AText_IsSentToEveryone_WhenItChanges_AndNotAgainForTheSame()
        {
            rig.Stations.SetLocalStation(1, Local());

            rig.Stations.SetLocalAtis(1, LocalText());
            rig.Stations.SetLocalAtis(1, LocalText());

            Sent sent = Assert.Single(rig.Outbox.Of<AtcAtis>());
            Assert.True(sent.Broadcast);
            Assert.False(sent.Guaranteed);
            var message = (AtcAtis)sent.Message;
            Assert.Equal((1, (byte)'B', Callsign, "EDDM 161450Z\nRWY 26"), (message.Slot, message.Letter, message.Callsign, message.Text));

            rig.Stations.SetLocalAtis(1, LocalText("C"));
            Assert.Equal((byte)'C', rig.Outbox.Messages<AtcAtis>().Last().Letter);
            Assert.Equal(2, rig.Outbox.Messages<AtcAtis>().Count());
        }

        [Fact]
        public void TheText_IsRepeatedEvery30Seconds_NotBefore()
        {
            rig.Stations.SetLocalStation(1, Local());
            rig.Stations.SetLocalAtis(1, LocalText(""));

            Advance(29.5);
            Assert.Single(rig.Outbox.Messages<AtcAtis>());
            Advance(1.0);
            Assert.Equal(2, rig.Outbox.Messages<AtcAtis>().Count());
            Advance(30.0);
            Assert.Equal(3, rig.Outbox.Messages<AtcAtis>().Count());
            Assert.Equal(0, rig.Outbox.Messages<AtcAtis>().Last().Letter);
        }

        [Fact]
        public void ATextBeforeItsStationIsAnnounced_GoesRightAfterTheFirstStationMessage()
        {
            rig.Stations.SetLocalStation(1, Local(positionKnown: false));
            rig.Stations.SetLocalAtis(1, LocalText());
            Advance(40);
            Assert.Empty(rig.Outbox.Sent);
            Assert.Empty(rig.Stations.Atis);

            rig.Stations.SetLocalStation(1, Local());

            Assert.Equal([typeof(AtcStation), typeof(AtcAtis)], rig.Outbox.Sent.Select(s => s.Message.GetType()));
        }

        [Fact]
        public void ANodeThatJoins_GetsTheTextRightAfterTheStations()
        {
            rig.Stations.SetLocalStation(0, Local("EDDM_TWR", 118_700));
            rig.Stations.SetLocalStation(1, Local());
            rig.Stations.SetLocalAtis(1, LocalText());
            rig.Outbox.Sent.Clear();

            Member(Higher);

            Assert.Equal([typeof(AtcStation), typeof(AtcStation), typeof(AtcAtis)], rig.Outbox.Sent.Select(s => s.Message.GetType()));
            Assert.All(rig.Outbox.Sent, s => Assert.Equal(Higher, s.To));
        }

        [Fact]
        public void TheLogoffOfTheStation_EndsTheText_WithoutAMessageForIt()
        {
            rig.Stations.SetLocalStation(1, Local());
            rig.Stations.SetLocalAtis(1, LocalText());
            rig.Outbox.Sent.Clear();

            rig.Stations.SetLocalStation(1, null);
            Advance(31);

            Assert.False(Assert.IsType<AtcStation>(Assert.Single(rig.Outbox.Sent).Message).Online);
            Assert.Empty(rig.Stations.Atis);

            // the next login has no text until its client answered
            rig.Stations.SetLocalStation(1, Local());
            Assert.Empty(rig.Outbox.Messages<AtcAtis>());
        }

        [Fact]
        public void ALocalStationLostToACrossingLogin_LosesItsText()
        {
            Member(Lower);
            rig.Stations.SetLocalStation(1, Local());
            rig.Stations.SetLocalAtis(1, LocalText());
            rig.Outbox.Sent.Clear();

            Receive(Lower, Station());
            Advance(31);

            Assert.Empty(rig.Outbox.Messages<AtcAtis>());
            Assert.Equal(("", ""), (Shown().Letter, Shown().Text)); // the other node's station, whose text has not come
        }

        [Fact]
        public void NoTextIsSent_OutsideASession_ButThisNodesOwnAtisIsListed()
        {
            rig.Session.Connected = false;

            rig.Stations.SetLocalStation(1, Local());
            rig.Stations.SetLocalAtis(1, LocalText());
            Advance(31);

            Assert.Empty(rig.Outbox.Sent);
            Assert.Equal(new AtcAtisEntry(Callsign, 128_525, "B", "EDDM 161450Z\nRWY 26"), Shown());
            Assert.Empty(AtisLog()); // the log is for the ATIS of others; the capture logs ours
        }

        // ---- receiving

        [Fact]
        public void AStationAndItsText_AreListed_AndARepeatChangesNothing()
        {
            BensAtis();

            Assert.Equal(new AtcAtisEntry(Callsign, 128_525, "B", "RWY 26"), Shown());
            int version = rig.Stations.AtisVersion;
            IReadOnlyList<AtcAtisEntry> read = rig.Stations.Atis;

            Receive(Higher, Station());
            Receive(Higher, Atis());
            Assert.Equal(version, rig.Stations.AtisVersion);

            Receive(Higher, Atis('C', "RWY 08"));
            Assert.Equal(version + 1, rig.Stations.AtisVersion);
            Assert.Equal(("C", "RWY 08"), (Shown().Letter, Shown().Text));
            Assert.Equal("B", read[0].Letter); // a list that was read stays what it was
        }

        [Fact]
        public void AStationWithoutAText_IsListedWithNeitherLetterNorText_AndOtherStationsAreNotListed()
        {
            Member(Higher);

            Receive(Higher, Station("EDDM_TWR", slot: 0, khz: 118_700));
            Receive(Higher, Station());

            Assert.Equal(new AtcAtisEntry(Callsign, 128_525, "", ""), Shown());
        }

        [Fact]
        public void ATextBeforeItsStation_IsShownOnceTheStationComes()
        {
            Member(Higher);
            Receive(Higher, Atis());
            Assert.Empty(rig.Stations.Atis);

            Receive(Higher, Station());

            Assert.Equal("RWY 26", Shown().Text);
        }

        [Fact]
        public void ATextForACallsignTheNodeDidNotAnnounce_IsNotShown()
        {
            Member(Higher);
            Member(Third);
            Receive(Higher, Station());

            Receive(Higher, Atis(callsign: "LSZH_ATIS")); // another station than it announced
            Receive(Third, Atis()); // the station of another node
            Receive(Higher, Atis(slot: 0)); // another slot

            Assert.Equal((Callsign, ""), (Shown().Callsign, Shown().Text));
        }

        [Fact]
        public void OfTwoNodesWithOneCallsign_TheTextOfTheOneThatHoldsItIsShown()
        {
            Member(Higher);
            Member(Lower);
            Receive(Higher, Station());
            Receive(Higher, Atis('H', "higher"));
            Receive(Lower, Station());
            Receive(Lower, Atis('L', "lower"));
            Assert.Equal("lower", Shown().Text);

            rig.Stations.OnPeerLeft(Lower);
            rig.Stations.DoWork();

            Assert.Equal("higher", Shown().Text);
        }

        [Fact]
        public void TheList_IsSortedByCallsign()
        {
            Member(Higher);
            Member(Third);
            Receive(Higher, Station("LSZH_ATIS"));
            Receive(Third, Station("EDDF_D_ATIS"));
            rig.Stations.SetLocalStation(1, Local("EDDF_A_ATIS"));

            Assert.Equal(["EDDF_A_ATIS", "EDDF_D_ATIS", "LSZH_ATIS"], rig.Stations.Atis.Select(a => a.Callsign));
        }

        // ---- what a peer sends is not trusted

        [Fact]
        public void AText_FromNoMember_FromThisNode_OrOnAnUnknownSlot_IsIgnored()
        {
            Member(Higher);
            Receive(Higher, Station());

            Receive(Third, Atis()); // never joined: nothing is kept for when it does
            Member(Third);
            Receive(Third, Station("LSZH_ATIS"));
            Receive(rig.Session.LocalId, Atis());
            Receive(Higher, Atis(slot: 2));

            Assert.All(rig.Stations.Atis, a => Assert.Equal("", a.Text));
        }

        [Theory]
        [InlineData("EDDM_TWR")] // a main station's controller info is not an ATIS (D4)
        [InlineData("_ATIS")]
        [InlineData("EDDM ATIS")]
        [InlineData("EDDM:_ATIS")]
        [InlineData("EDDM_TOO_LONG_ATIS")]
        public void ATextForACallsignThatIsNoAtisStation_IsDropped(string callsign)
        {
            Member(Higher);
            Receive(Higher, Station()); // the text of the same slot before the wrong one
            Receive(Higher, Atis(text: "GOOD"));

            Receive(Higher, Atis(text: "BAD", callsign: callsign));

            Assert.Equal("GOOD", Shown().Text);
        }

        [Theory]
        [InlineData('b')]
        [InlineData('1')]
        [InlineData('\0')]
        [InlineData('\u001b')]
        public void ALetterThatIsNotAToZ_IsNone(char letter)
        {
            Member(Higher);
            Receive(Higher, Station());

            Receive(Higher, Atis(letter));

            Assert.Equal("", Shown().Letter);
        }

        [Fact]
        public void ControlCharacters_AreRemoved_TheLineBreaksStay()
        {
            Member(Higher);
            Receive(Higher, Station());

            Receive(Higher, Atis(text: "ONE\r\n\u001b[31mTWO\0\t\u007f\u0085\nTHREE"));

            Assert.Equal("ONE\n[31mTWO\nTHREE", Shown().Text);
        }

        [Fact]
        public void ATextOverTheLimit_IsCutAtAWholeLine()
        {
            Member(Higher);
            Receive(Higher, Station());
            string line = new('é', 200); // 400 bytes

            Receive(Higher, Atis(text: line + "\n" + line + "\n" + line + "\nshort"));

            Assert.Equal(line + "\n" + line, Shown().Text);
            Assert.True(Encoding.UTF8.GetByteCount(Shown().Text) <= AtcGateway.MaxAtisTextBytes);
        }

        [Fact]
        public void ANullText_IsEmpty()
        {
            Member(Higher);
            Receive(Higher, Station());

            Receive(Higher, Atis(text: null!));

            Assert.Equal(("B", ""), (Shown().Letter, Shown().Text));
        }

        // ---- dropping

        [Fact]
        public void TheLogoffOfTheStation_DropsItsText()
        {
            BensAtis();

            Receive(Higher, Station(online: false));
            Assert.Empty(rig.Stations.Atis);

            Receive(Higher, Station());
            Assert.Equal("", Shown().Text);
        }

        [Fact]
        public void TheExpiryOfTheStation_DropsItsText()
        {
            BensAtis();

            Advance(36);
            Assert.Empty(rig.Stations.Atis);

            Receive(Higher, Station());
            Assert.Equal("", Shown().Text);
        }

        [Fact]
        public void TheMemberThatLeaves_TakesItsText()
        {
            BensAtis();

            rig.Stations.OnPeerLeft(Higher);
            rig.Stations.DoWork();
            Assert.Empty(rig.Stations.Atis);

            Member(Higher);
            Receive(Higher, Station());
            Assert.Equal("", Shown().Text);
        }

        [Fact]
        public void ATextNotHeardFor65Seconds_IsDropped_ThoughItsStationStays()
        {
            BensAtis();

            for (int i = 0; i < 6; i++) // the station's heartbeat goes on
            {
                Advance(10);
                Receive(Higher, Station());
            }
            Advance(4);
            Assert.Equal("RWY 26", Shown().Text);

            Advance(2);

            Assert.Equal(("", ""), (Shown().Letter, Shown().Text));
        }

        // ---- the event log

        [Fact]
        public void TheEventLog_SaysWhenAnAtisComes_GetsANewLetter_AndGoes()
        {
            Member(Higher);
            // a station and its text of one tick are one line
            rig.Stations.Handle(SessionRig.From(Higher), Station());
            rig.Stations.Handle(SessionRig.From(Higher), Atis());
            rig.Stations.DoWork();
            Assert.Equal(["ATIS EDDM_ATIS is on, information B"], AtisLog());

            Receive(Higher, Atis());
            Receive(Higher, Atis(text: "another text"));
            Assert.Single(AtisLog());

            Advance(5);
            Receive(Higher, Atis('C'));
            Advance(5);
            Receive(Higher, Station(online: false));

            Assert.Equal(["ATIS EDDM_ATIS is on, information B", "ATIS EDDM_ATIS: information C", "ATIS EDDM_ATIS is gone"], AtisLog());
        }

        [Fact]
        public void APeerThatFlapsItsLetter_GetsOneLineEvery5Seconds()
        {
            BensAtis();
            rig.Log.Events.Clear();

            for (int i = 0; i < 1000; i++) // ten seconds of a new letter on every tick
            {
                rig.Clock.Advance(0.01);
                Receive(Higher, Atis(i % 2 == 0 ? 'C' : 'D'));
            }

            Assert.InRange(AtisLog().Count(), 0, 2);
            Receive(Higher, Atis('E'));
            Advance(5);
            Assert.Equal("ATIS EDDM_ATIS: information E", AtisLog().Last()); // it still says where the flapping ended
        }
    }
}
