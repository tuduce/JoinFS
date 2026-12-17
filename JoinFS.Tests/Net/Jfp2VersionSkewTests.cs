using System.Buffers.Binary;
using JoinFS.Net;
using JoinFS.Net.Jfp2;
using JoinFS.Net.Jfp2.Codecs;
using JoinFS.Net.Legacy;

namespace JoinFS.Tests.Net
{
    /// <summary>
    /// Builds that speak different JFP2 versions, side by side: each node gets its own profile
    /// (<see cref="Jfp2Profile"/>), as an older or a newer build would have.
    /// </summary>
    public class Jfp2VersionSkewTests
    {
        /// <summary>
        /// A Position version 2 for tests only: version 1's layout and a marker byte, so the size of a
        /// datagram tells which version travelled, and decoding checks it got the version it expects.
        /// </summary>
        sealed class PositionV2TestCodec : ICodec<PositionUpdate>
        {
            public const byte Marker = 0xB2;
            public const int Size = PositionV1Codec.Size + 1;
            static readonly PositionV1Codec V1 = new();

            public byte MessageClass => MessageClasses.Position;
            public byte SchemaVersion => 2;

            public int Encode(in PositionUpdate value, Span<byte> dest)
            {
                int length = V1.Encode(value, dest);
                dest[length] = Marker;
                return length + 1;
            }

            public PositionUpdate Decode(ReadOnlySpan<byte> src)
            {
                if (src.Length != Size || src[Size - 1] != Marker) throw new InvalidOperationException("not a test Position v2");
                return V1.Decode(src);
            }
        }

        /// <summary>An Event version 2 for tests only, like <see cref="PositionV2TestCodec"/>: a guaranteed class in two versions.</summary>
        sealed class EventV2TestCodec : ICodec<EventUpdate>
        {
            public const byte Marker = 0xE2;
            public const int Size = EventV1Codec.Size + 1;
            static readonly EventV1Codec V1 = new();

            public byte MessageClass => MessageClasses.Event;
            public byte SchemaVersion => 2;

            public int Encode(in EventUpdate value, Span<byte> dest)
            {
                int length = V1.Encode(value, dest);
                dest[length] = Marker;
                return length + 1;
            }

            public EventUpdate Decode(ReadOnlySpan<byte> src)
            {
                if (src.Length != Size || src[Size - 1] != Marker) throw new InvalidOperationException("not a test Event v2");
                return V1.Decode(src);
            }
        }

        /// <summary>A newer build: this build's classes, with Event at versions 1 and 2.</summary>
        static readonly Jfp2Profile EventV2 = Jfp2Profile.Default.With(
            Jfp2Profile.Default.ForKind<EventUpdate>(MessageKind.Event).WithCodecs(new EventV1Codec(), new EventV2TestCodec()));

        /// <summary>A newer build: this build's classes, with Position at versions 1 and 2.</summary>
        static readonly Jfp2Profile PositionV2 = Jfp2Profile.Default.With(
            Jfp2Profile.Default.ForKind<PositionUpdate>(MessageKind.Position).WithCodecs(new PositionV1Codec(), new PositionV2TestCodec()));

        /// <summary>An older build: one that has no Notes class yet.</summary>
        static readonly Jfp2Profile NoNotes = Jfp2Profile.Default.Without(MessageClasses.Notes);

        static TestNode Node(TestMesh mesh, string ip, Jfp2Profile profile) => mesh.Add(ip, 6112, new LegacyPlugin(), new Jfp2Plugin(profile: profile));

        static Jfp2Plugin Jfp2Of(TestNode node) => node.Core.Plugins.OfType<Jfp2Plugin>().Single();

        static void SendPosition(TestNode from, TestNode to, uint id, double latitude)
        {
            from.Core.Objects.SetIdentity(from.Id, new IdentityUpdate
            {
                ObjectId = id, IsAircraft = true, IsPlane = true, Callsign = "SK" + id, Model = "M", Livery = "", IcaoType = "C172",
                IcaoAirline = "", Registration = "", FlightNumber = "", ClassCode = "", Wtc = "", TypeRole = 1,
            });
            from.Core.SendTo(to.Id, new PositionUpdate { ObjectId = id, NetTime = 1, Latitude = latitude, StateFlags = PositionStateFlags.UserControlled }, false);
        }

        static NotesBundle Note(string text) => new()
        {
            Scope = CommsScope.Single,
            Users = [new NotesUser { Guid = Guid.NewGuid(), Nickname = "N", Callsign = "C", Notes = [new CommsNote { NoteId = 1, Channel = 1, Text = text }] }],
        };

        /// <summary>Payload sizes of the JFP2 Position datagrams one node sent another.</summary>
        static List<int> PositionPayloads(TestMesh mesh, TestNode from, TestNode to) =>
            mesh.Network.Log.Where(d => d.From.Equals(from.EndPoint) && d.To.Equals(to.EndPoint) && d.Data[0] == Envelope.Magic)
                .Select(d => (Envelope: Envelope.ReadFrom(d.Data, out int consumed), Payload: d.Data.Length - consumed))
                .Where(d => !d.Envelope.IsInternal && d.Envelope.RawMessageClass == MessageClasses.Position)
                .Select(d => d.Payload).ToList();

        [Fact]
        public void Profile_OffersAreItsClasses()
        {
            Assert.Equal(PositionV2.Offers.Count, Jfp2Profile.Default.Offers.Count);
            SchemaOffer position = PositionV2.Offers.Single(o => o.MessageClass == MessageClasses.Position);
            Assert.Equal((1, 2), (position.MinVersion, position.MaxVersion));
            Assert.Equal(Jfp2Profile.Default.Offers.Select(o => o.MessageClass), PositionV2.Offers.Select(o => o.MessageClass)); // replaced in place
            Assert.DoesNotContain(NoNotes.Offers, o => !o.Internal && o.MessageClass == MessageClasses.Notes);
            Assert.Null(NoNotes.ForKind(MessageKind.Notes));
        }

        [Fact]
        public void OlderAndNewerBuilds_AgreeWhatEachPairSpeaks_AndAClassOneLacksGoesOverLegacyForThatPairOnly()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", PositionV2);
            TestNode older = Node(mesh, "198.51.100.2", NoNotes);
            TestNode newer = Node(mesh, "192.0.2.3", PositionV2);
            hub.Core.Mesh.Create(false, 0, false, "");
            older.Core.Mesh.Join(hub.EndPoint, 0);
            newer.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            // the highest version both sides of each pair speak
            Assert.Equal(1, Jfp2Of(hub).VersionFor(older.Id, MessageKind.Position));
            Assert.Equal(1, Jfp2Of(older).VersionFor(hub.Id, MessageKind.Position));
            Assert.Equal(2, Jfp2Of(hub).VersionFor(newer.Id, MessageKind.Position));
            Assert.Equal(2, Jfp2Of(newer).VersionFor(hub.Id, MessageKind.Position));
            Assert.Equal(1, Jfp2Of(newer).VersionFor(older.Id, MessageKind.Position));

            // Notes: not with the older build, in either direction; still JFP2 between the others
            Assert.Equal(0, Jfp2Of(hub).VersionFor(older.Id, MessageKind.Notes));
            Assert.Equal("Legacy", hub.Core.Route(older.Id, MessageKind.Notes)!.Name);
            Assert.Equal("Legacy", older.Core.Route(hub.Id, MessageKind.Notes)!.Name);
            Assert.Equal("Legacy", newer.Core.Route(older.Id, MessageKind.Notes)!.Name);
            Assert.Equal("JFP2", hub.Core.Route(newer.Id, MessageKind.Notes)!.Name);
            Assert.Equal("JFP2", newer.Core.Route(hub.Id, MessageKind.Notes)!.Name);
            Assert.Equal("JFP2", hub.Core.Route(older.Id, MessageKind.Position)!.Name);

            mesh.Network.Log.Clear();
            hub.Core.SendTo(older.Id, Note("to older"), true);
            hub.Core.SendTo(newer.Id, Note("to newer"), true);
            SendPosition(hub, older, 1, 10);
            SendPosition(hub, newer, 1, 20);
            mesh.Run(1);

            Assert.Equal("to older", Assert.Single(older.Messages<NotesBundle>()).Users[0].Notes[0].Text);
            Assert.Equal("to newer", Assert.Single(newer.Messages<NotesBundle>()).Users[0].Notes[0].Text);
            Assert.Equal(10, Assert.Single(older.Messages<PositionUpdate>()).Latitude);
            Assert.Equal(20, Assert.Single(newer.Messages<PositionUpdate>()).Latitude);
            Assert.Equal([PositionV1Codec.Size], PositionPayloads(mesh, hub, older));
            Assert.Equal([PositionV2TestCodec.Size], PositionPayloads(mesh, hub, newer));
        }

        /// <summary>
        /// The capabilities a build advertises are its profile's (§5.4): none in this build, but builds
        /// that differ in them agree, per pair, the bits both advertise, and keep every class agreement.
        /// </summary>
        [Fact]
        public void BuildsWithOtherCapabilities_AgreeTheBitsBothAdvertise()
        {
            const ulong x = 1UL << 1, y = 1UL << 2; // bit 0 is Segments, which this build advertises
            Assert.Equal(Jfp2Capabilities.Segments, Jfp2Profile.Default.Capabilities);
            Assert.Equal(x | y, NoNotes.WithCapabilities(x | y).Without(MessageClasses.Event).Capabilities); // kept by With/Without
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", Jfp2Profile.Default.WithCapabilities(x | y));
            TestNode a = Node(mesh, "198.51.100.2", Jfp2Profile.Default.WithCapabilities(x));
            TestNode b = Node(mesh, "192.0.2.3", Jfp2Profile.Default);
            hub.Core.Mesh.Create(false, 0, false, "");
            a.Core.Mesh.Join(hub.EndPoint, 0);
            b.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            Assert.Equal(x, Jfp2Of(hub).AgreedCapabilitiesWith(a.Id));
            Assert.Equal(x, Jfp2Of(a).AgreedCapabilitiesWith(hub.Id));
            Assert.Equal(0UL, Jfp2Of(hub).AgreedCapabilitiesWith(b.Id));
            Assert.Equal(0UL, Jfp2Of(a).AgreedCapabilitiesWith(b.Id));
            Assert.Equal(1, Jfp2Of(a).VersionFor(hub.Id, MessageKind.Position));
            Assert.Equal(1, Jfp2Of(b).VersionFor(hub.Id, MessageKind.Notes));
        }

        // ------------------------------------------------ the ATC classes (stage 6 of atc-fsd)

        /// <summary>An older build: one that has neither ATC class (23, 24).</summary>
        static readonly Jfp2Profile NoAtc = Jfp2Profile.Default.Without(MessageClasses.AtcStation).Without(MessageClasses.AtcRelay);

        static AtcStation Station() => new() { Slot = 0, Online = true, Facility = 4, Frequency = 118_700, Callsign = "EDDM_TWR", Name = "Carla" };

        /// <summary>Application datagrams of a class one node sent another.</summary>
        static int Sent(TestMesh mesh, TestNode from, TestNode to, byte messageClass) =>
            mesh.Network.Log.Count(d => d.From.Equals(from.EndPoint) && d.To.Equals(to.EndPoint) && d.Data[0] == Envelope.Magic
                && (d.Data[2] & (byte)EnvelopeFlags.Internal) == 0 && d.Data[7] == messageClass);

        /// <summary>
        /// A build with the ATC classes, one without them and one that speaks legacy only, in one session: the classes go
        /// to the first and to nobody else, legacy never carries them, and everything else still flows.
        /// </summary>
        [Fact]
        public void AtcClasses_GoOnlyToABuildThatHasThem_AndNothingElseBreaks()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", Jfp2Profile.Default);
            TestNode newer = Node(mesh, "198.51.100.2", Jfp2Profile.Default);
            TestNode older = Node(mesh, "192.0.2.3", NoAtc);
            TestNode legacyOnly = mesh.Add("192.0.2.4", 6112, new LegacyPlugin());
            hub.Core.Mesh.Create(false, 0, false, "");
            foreach (TestNode node in new[] { newer, older, legacyOnly }) node.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            Assert.Equal("JFP2", hub.Core.Route(newer.Id, MessageKind.AtcStation)!.Name);
            Assert.Equal("JFP2", hub.Core.Route(newer.Id, MessageKind.AtcRelay)!.Name);
            Assert.Equal("JFP2", newer.Core.Route(hub.Id, MessageKind.AtcRelay)!.Name);
            foreach (TestNode node in new[] { older, legacyOnly })
            {
                Assert.Null(hub.Core.Route(node.Id, MessageKind.AtcStation));
                Assert.Null(hub.Core.Route(node.Id, MessageKind.AtcRelay));
            }
            Assert.Null(older.Core.Route(hub.Id, MessageKind.AtcRelay));
            Assert.Equal(0, Jfp2Of(hub).VersionFor(older.Id, MessageKind.AtcStation));
            Assert.Equal(1, Jfp2Of(hub).VersionFor(newer.Id, MessageKind.AtcStation));
            Assert.Equal("JFP2", hub.Core.Route(older.Id, MessageKind.Position)!.Name); // the rest of the older build's link is as before

            mesh.Network.Log.Clear();
            hub.Core.Broadcast(Station(), false);
            hub.Core.SendTo(older.Id, new AtcRelay { Line = "#TMEDDM_TWR:EDDM_APP:hi" }, true);
            hub.Core.SendTo(legacyOnly.Id, new AtcRelay { Line = "#TMEDDM_TWR:EDDM_APP:hi" }, true);
            hub.Core.SendTo(newer.Id, new AtcRelay { Line = "#TMEDDM_TWR:EDDM_APP:hi" }, true);
            SendPosition(hub, older, 1, 10);
            SendPosition(hub, legacyOnly, 1, 11);
            hub.Core.SendTo(older.Id, Note("still works"), true);
            mesh.Run(2);

            Assert.Equal("Carla", Assert.Single(newer.Messages<AtcStation>()).Name);
            Assert.Equal("#TMEDDM_TWR:EDDM_APP:hi", Assert.Single(newer.Messages<AtcRelay>()).Line);
            Assert.Empty(older.Messages<AtcStation>());
            Assert.Empty(older.Messages<AtcRelay>());
            Assert.Empty(legacyOnly.Messages<AtcStation>());
            Assert.Empty(legacyOnly.Messages<AtcRelay>());
            Assert.Equal(0, Sent(mesh, hub, older, MessageClasses.AtcStation) + Sent(mesh, hub, older, MessageClasses.AtcRelay));
            Assert.Equal(0, Jfp2Of(hub).GuaranteedPendingCount); // nothing waits for an acknowledgement that cannot come
            Assert.Equal(10, Assert.Single(older.Messages<PositionUpdate>()).Latitude);
            Assert.Equal(11, Assert.Single(legacyOnly.Messages<PositionUpdate>()).Latitude);
            Assert.Equal("still works", Assert.Single(older.Messages<NotesBundle>()).Users[0].Notes[0].Text);
        }

        /// <summary>
        /// Two builds with the classes that reach each other through a hub that lacks them: the hop does not agree them, so
        /// the senders do not send, and the traffic that is agreed (Event) passes through the same hub.
        /// </summary>
        [Fact]
        public void AtcClasses_ThroughARelayThatLacksThem_AreNotSent_AndOtherTrafficPasses()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", NoAtc);
            TestNode a = Node(mesh, "198.51.100.2", Jfp2Profile.Default);
            TestNode b = Node(mesh, "192.0.2.3", Jfp2Profile.Default);
            mesh.Partition(a, b); // they can only reach each other through the hub
            hub.Core.Mesh.Create(false, 0, false, "");
            a.Core.Mesh.Join(hub.EndPoint, 0);
            b.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);
            Assert.Equal(hub.Id, Jfp2Of(a).NextHopNode(b.Id));

            mesh.Network.Log.Clear();
            a.Core.SendTo(b.Id, Station(), false);
            a.Core.SendTo(b.Id, new AtcRelay { Line = "$HOEDDM_TWR:EDDM_APP:DLH4TK" }, true);
            a.Core.SendTo(b.Id, new EventUpdate { ObjectId = 1, EventId = 5 }, true);
            mesh.Run(2);

            Assert.Equal(0, Sent(mesh, a, hub, MessageClasses.AtcStation) + Sent(mesh, a, hub, MessageClasses.AtcRelay));
            Assert.Empty(b.Messages<AtcStation>());
            Assert.Empty(b.Messages<AtcRelay>());
            Assert.Equal(5u, Assert.Single(b.Messages<EventUpdate>()).EventId);
            Assert.Equal(0, Jfp2Of(a).GuaranteedPendingCount);
        }

        /// <summary>The classes cross a relay that has them: they arrive from their origin, and the guaranteed line is acknowledged.</summary>
        [Fact]
        public void AtcClasses_ThroughARelayThatHasThem_ArriveFromTheirOrigin()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", Jfp2Profile.Default);
            TestNode a = Node(mesh, "198.51.100.2", Jfp2Profile.Default);
            TestNode b = Node(mesh, "192.0.2.3", Jfp2Profile.Default);
            mesh.Partition(a, b);
            hub.Core.Mesh.Create(false, 0, false, "");
            a.Core.Mesh.Join(hub.EndPoint, 0);
            b.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            a.Core.SendTo(b.Id, Station(), false);
            a.Core.SendTo(b.Id, new AtcRelay { Line = "$HOEDDM_TWR:EDDM_APP:DLH4TK" }, true);
            mesh.Run(2);

            var (stationMeta, station) = Assert.Single(b.MessagesWithMeta<AtcStation>());
            Assert.Equal(("EDDM_TWR", a.Id, true), (station.Callsign, stationMeta.Sender, stationMeta.Forwarded));
            var (relayMeta, relay) = Assert.Single(b.MessagesWithMeta<AtcRelay>());
            Assert.Equal(("$HOEDDM_TWR:EDDM_APP:DLH4TK", a.Id, true), (relay.Line, relayMeta.Sender, relayMeta.Forwarded));
            Assert.Equal(0, Jfp2Of(a).GuaranteedPendingCount);
        }

        /// <summary>
        /// A build without the ATIS text class (atis stage 2) is not sent it, and it goes on getting the station of the
        /// same node; legacy never carries it.
        /// </summary>
        [Fact]
        public void AtcAtis_GoesOnlyToABuildThatHasIt_AndTheStationStillFlows()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", Jfp2Profile.Default);
            TestNode newer = Node(mesh, "198.51.100.2", Jfp2Profile.Default);
            TestNode older = Node(mesh, "192.0.2.3", Jfp2Profile.Default.Without(MessageClasses.AtcAtis));
            TestNode legacyOnly = mesh.Add("192.0.2.4", 6112, new LegacyPlugin());
            hub.Core.Mesh.Create(false, 0, false, "");
            foreach (TestNode node in new[] { newer, older, legacyOnly }) node.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            Assert.Equal("JFP2", hub.Core.Route(newer.Id, MessageKind.AtcAtis)!.Name);
            Assert.Null(hub.Core.Route(older.Id, MessageKind.AtcAtis));
            Assert.Null(hub.Core.Route(legacyOnly.Id, MessageKind.AtcAtis));
            Assert.Null(older.Core.Route(hub.Id, MessageKind.AtcAtis));
            Assert.Equal("JFP2", hub.Core.Route(older.Id, MessageKind.AtcStation)!.Name);

            mesh.Network.Log.Clear();
            hub.Core.Broadcast(Station(), false);
            hub.Core.Broadcast(new AtcAtis { Slot = 0, Letter = (byte)'B', Callsign = "EDDM_ATIS", Text = "RWY 26L" }, false);
            mesh.Run(2);

            Assert.Equal("RWY 26L", Assert.Single(newer.Messages<AtcAtis>()).Text);
            Assert.Empty(older.Messages<AtcAtis>());
            Assert.Empty(legacyOnly.Messages<AtcAtis>());
            Assert.Equal(0, Sent(mesh, hub, older, MessageClasses.AtcAtis));
            Assert.Equal("Carla", Assert.Single(older.Messages<AtcStation>()).Name);
        }

        // ------------------------------------------------ guaranteed ids through a translating relay (spec §4.4)

        /// <summary>
        /// A hub and a node A that speak Event v2, and two older targets T1 and T2 (Event v1) that A
        /// reaches only through the hub: the hub translates A's guaranteed Events. The hub's own ids
        /// start at <paramref name="hubFirstId"/>.
        /// </summary>
        sealed class TranslatingHub
        {
            public readonly TestMesh Mesh = new();
            public readonly TestNode Hub, A, T1, T2;

            public TranslatingHub(ushort hubFirstId = 1)
            {
                Hub = Mesh.Add("203.0.113.1", 6112, new LegacyPlugin(), new Jfp2Plugin(hubFirstId, profile: EventV2));
                A = Node(Mesh, "198.51.100.2", EventV2);
                T1 = Node(Mesh, "192.0.2.3", Jfp2Profile.Default);
                T2 = Node(Mesh, "192.0.2.4", Jfp2Profile.Default);
                Mesh.Partition(A, T1);
                Mesh.Partition(A, T2);
                Hub.Core.Mesh.Create(false, 0, false, "");
                foreach (TestNode node in new[] { A, T1, T2 }) node.Core.Mesh.Join(Hub.EndPoint, 0);
                Mesh.Run(25);
                Assert.Equal(Hub.Id, Jfp2Of(A).NextHopNode(T1.Id));
                Assert.Equal(2, Jfp2Of(A).VersionFor(T1.Id, MessageKind.Event)); // the hop's version
                Assert.Equal(1, Jfp2Of(Hub).VersionFor(T1.Id, MessageKind.Event));
            }

            /// <summary>A's own Forwarded Event v2 for <paramref name="target"/>, guaranteed with <paramref name="id"/>, as A's plugin would send it.</summary>
            public void FromA(TestNode target, ushort id, uint eventId)
            {
                Assert.True(Jfp2Of(A).TryGetHopIds(Hub.Id, out ushort local, out ushort remote));
                byte[] payload = new byte[EventV2TestCodec.Size];
                new EventV2TestCodec().Encode(new EventUpdate { ObjectId = 1, EventId = eventId }, payload);
                var envelope = new Envelope(EnvelopeFlags.Guaranteed | EnvelopeFlags.Forwarded, local, remote, MessageClasses.Event, id, 0, 1,
                    A.Id, target.Id);
                byte[] datagram = new byte[envelope.WireSize + payload.Length];
                payload.CopyTo(datagram, envelope.WriteTo(datagram));
                A.Core.Transport.Send(Hub.EndPoint, datagram);
            }

            /// <summary>The envelopes of the guaranteed application datagrams one node sent another.</summary>
            public List<Envelope> Guaranteed(TestNode from, TestNode to) =>
                Mesh.Network.Log.Where(d => d.From.Equals(from.EndPoint) && d.To.Equals(to.EndPoint) && d.Data[0] == Envelope.Magic)
                    .Select(d => Envelope.ReadFrom(d.Data, out _)).Where(e => e.IsGuaranteed && !e.IsInternal).ToList();

            /// <summary>The GuaranteedDone envelopes one node sent another.</summary>
            public List<Envelope> Acks(TestNode from, TestNode to) =>
                Mesh.Network.Log.Where(d => d.From.Equals(from.EndPoint) && d.To.Equals(to.EndPoint) && d.Data[0] == Envelope.Magic)
                    .Select(d => Envelope.ReadFrom(d.Data, out _)).Where(e => e.IsInternal && e.RawMessageClass == MessageClasses.GuaranteedDone).ToList();
        }

        static bool IsGuaranteedDone(byte[] data) =>
            data[0] == Envelope.Magic && (data[2] & (byte)EnvelopeFlags.Internal) != 0 && data[7] == MessageClasses.GuaranteedDone;

        /// <summary>
        /// One message of A to two targets may share an id (§4.4): the hub that translates it
        /// deduplicates per (origin, target, id), so both get it, and acknowledges each upstream in the
        /// target's name. Keyed by (origin, id), as before, the second was taken for a duplicate.
        /// </summary>
        [Fact]
        public void TranslatingRelay_SameIdToTwoTargets_DeliversBoth()
        {
            var t = new TranslatingHub();
            t.Mesh.Network.Log.Clear();
            t.FromA(t.T1, 40, 1001);
            t.FromA(t.T2, 40, 1001);
            t.Mesh.Run(1);

            Assert.Equal(1001u, Assert.Single(t.T1.MessagesWithMeta<EventUpdate>(), m => m.Meta.Sender == t.A.Id).Message.EventId);
            Assert.Equal(1001u, Assert.Single(t.T2.MessagesWithMeta<EventUpdate>(), m => m.Meta.Sender == t.A.Id).Message.EventId);
            List<Envelope> acks = t.Acks(t.Hub, t.A);
            Assert.Equal(2, acks.Count);
            Assert.All(acks, ack => Assert.True(ack.IsForwarded && ack.Target == t.A.Id));
            Assert.Equal([t.T1.Id, t.T2.Id], acks.Select(ack => ack.Origin).ToList());
            Assert.Equal(0, Jfp2Of(t.Hub).GuaranteedPendingCount);
        }

        /// <summary>
        /// The hub re-sends A's message under A's id, not one from its own counter (here far from A's):
        /// the target deduplicates by A's ids, where one of the hub's could collide with A's own.
        /// </summary>
        [Fact]
        public void TranslatingRelay_KeepsTheOriginsId()
        {
            var t = new TranslatingHub(hubFirstId: 5000);
            t.Mesh.Network.Log.Clear();
            t.A.Core.SendTo(t.T1.Id, new EventUpdate { ObjectId = 1, EventId = 7 }, true);
            t.Mesh.Run(1);

            Envelope upstream = Assert.Single(t.Guaranteed(t.A, t.Hub));
            Envelope downstream = Assert.Single(t.Guaranteed(t.Hub, t.T1));
            Assert.Equal(upstream.GuaranteedId, downstream.GuaranteedId);
            Assert.True(upstream.GuaranteedId < 5000);
            Assert.Equal(t.A.Id, downstream.Origin);
            Assert.Equal(7u, Assert.Single(t.T1.Messages<EventUpdate>()).EventId);
            Assert.Equal(0, Jfp2Of(t.A).GuaranteedPendingCount); // the hub's ack in T1's name cleared A's entry
            Assert.Equal(0, Jfp2Of(t.Hub).GuaranteedPendingCount);
        }

        /// <summary>
        /// The hub holds A's message for T1 and for T2 under one id. T1's ack clears only T1's copy: T2's,
        /// whose acks are lost for a while, is retransmitted until T2 acknowledges it, and T2 gets it once.
        /// </summary>
        [Fact]
        public void TranslatingRelay_AckForOneTarget_DoesNotClearTheOther()
        {
            var t = new TranslatingHub();
            int lost = 0;
            var partition = t.Mesh.Network.Filter;
            t.Mesh.Network.Filter = (from, to, data) => partition(from, to, data)
                && !(from.Equals(t.T2.EndPoint) && to.Equals(t.Hub.EndPoint) && IsGuaranteedDone(data) && lost++ < 2);
            t.Mesh.Network.Log.Clear();
            t.FromA(t.T1, 41, 2001);
            t.FromA(t.T2, 41, 2001);
            t.Mesh.Run(1);

            Assert.Equal(1, Jfp2Of(t.Hub).GuaranteedPendingCount); // T2's copy only

            t.Mesh.Run(10);
            Assert.True(t.Guaranteed(t.Hub, t.T2).Count >= 3); // retransmitted while its acks were lost
            Assert.All(t.Guaranteed(t.Hub, t.T2), e => Assert.Equal(41, e.GuaranteedId));
            Assert.Single(t.Guaranteed(t.Hub, t.T1));
            Assert.Single(t.T2.Messages<EventUpdate>(), e => e.EventId == 2001);
            Assert.Equal(0, Jfp2Of(t.Hub).GuaranteedPendingCount);
        }

        /// <summary>
        /// The hub's own message to T1 and A's message it translates for T1 carry the same id. T1's
        /// Forwarded ack of A's message, from T1 to A, clears only the entry of that origin and target;
        /// the hub's own message stays pending until T1's plain ack of it arrives.
        /// </summary>
        [Fact]
        public void TranslatingRelay_DownstreamAck_ClearsTheEntryOfItsOriginAndTarget()
        {
            const ushort id = 777;
            var t = new TranslatingHub(hubFirstId: id);
            bool dropPlainAcks = true;
            var partition = t.Mesh.Network.Filter;
            t.Mesh.Network.Filter = (from, to, data) => partition(from, to, data)
                && !(dropPlainAcks && from.Equals(t.T1.EndPoint) && to.Equals(t.Hub.EndPoint) && IsGuaranteedDone(data)
                    && (data[2] & (byte)EnvelopeFlags.Forwarded) == 0);
            t.Mesh.Network.Log.Clear();
            t.Hub.Core.SendTo(t.T1.Id, new EventUpdate { ObjectId = 1, EventId = 3001 }, true);
            t.FromA(t.T1, id, 3002);
            t.Mesh.Run(1);

            Assert.All(t.Guaranteed(t.Hub, t.T1), e => Assert.Equal(id, e.GuaranteedId)); // the collision this test is about
            Assert.Contains(t.T1.Messages<EventUpdate>(), e => e.EventId == 3001);
            Assert.Contains(t.T1.Messages<EventUpdate>(), e => e.EventId == 3002);
            Assert.Equal(1, Jfp2Of(t.Hub).GuaranteedPendingCount); // its own, whose ack was lost

            dropPlainAcks = false;
            t.Mesh.Run(3);
            Assert.Equal(0, Jfp2Of(t.Hub).GuaranteedPendingCount);
            Assert.Single(t.T1.Messages<EventUpdate>(), e => e.EventId == 3001);
            Assert.Single(t.T1.Messages<EventUpdate>(), e => e.EventId == 3002);
        }

        /// <summary>
        /// Spec §4.5 and §7.7: the relay decodes with the version the sender's hop agreed, and the core
        /// re-sends it encoded in the version the target agreed.
        /// </summary>
        [Fact]
        public void RelayBetweenVersions_DecodesTheSendersVersionAndReencodesTheTargets()
        {
            var mesh = new TestMesh();
            TestNode hub = Node(mesh, "203.0.113.1", PositionV2);
            TestNode a = Node(mesh, "198.51.100.2", PositionV2);
            TestNode b = Node(mesh, "192.0.2.3", Jfp2Profile.Default);
            mesh.Partition(a, b); // they can only reach each other through the hub
            hub.Core.Mesh.Create(false, 0, false, "");
            a.Core.Mesh.Join(hub.EndPoint, 0);
            b.Core.Mesh.Join(hub.EndPoint, 0);
            mesh.Run(25);

            Assert.Equal(hub.Id, Jfp2Of(a).NextHopNode(b.Id));
            Assert.Equal(2, Jfp2Of(a).VersionFor(b.Id, MessageKind.Position)); // the hop's version
            Assert.Equal(1, Jfp2Of(hub).VersionFor(b.Id, MessageKind.Position));

            mesh.Network.Log.Clear();
            SendPosition(a, b, 7, 33.25);
            mesh.Run(0.5);

            Assert.Equal([PositionV2TestCodec.Size], PositionPayloads(mesh, a, hub));
            Assert.Equal([PositionV1Codec.Size], PositionPayloads(mesh, hub, b));
            var (meta, position) = Assert.Single(b.MessagesWithMeta<PositionUpdate>());
            Assert.Equal(a.Id, meta.Sender);
            Assert.Equal(33.25, position.Latitude);
            Assert.Equal(7u, position.ObjectId);
            Assert.Equal("SK7", Assert.Single(b.Messages<IdentityUpdate>()).Callsign);
            Assert.Empty(hub.Messages<PositionUpdate>());
        }
    }
}
