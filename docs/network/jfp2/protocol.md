# JFP2: the JoinFS Protocol, version 2

**Specification, edition 2.** It defines the wire format and the behaviour that two JFP2 nodes need
to interoperate. It does not say why the protocol looks this way (`rationale.md`), how the code
implements it (`implementation.md`), or what is still to be built (`roadmap.md`).

**Status of this edition.** Edition 1 is the wire of JoinFS 26.6, the first release that speaks
JFP2. Edition 2 is the wire of the build that follows it (the `jfp2-standalone` work): it grows edition 1
within the rules of §5.8 and §10, and adds what a node needs to create, join, stay in and leave a session,
use the hub directory and be relayed with no legacy datagram involved, over IPv4 and IPv6. Every section
and row an edition adds says "edition 2"; everything else is edition 1 unchanged, and a node of edition 1
interoperates with a node of edition 2 as §12.2 says. §5.8 and §10 bind. Where the implementation does not
yet do something this edition specifies, or the reverse, `implementation.md` §2 says so.

**What edition 2 adds.** Admission of a stranger and non-member sessions (§5.9); Join, JoinResult,
MemberList, MemberAnnounce and MemberLeave (§5.10, §5.11); the choice between JFP2 and legacy to join
(§5.12); RouteQuery and RouteAnswer and the bridge to nodes that speak legacy only (§5.13); endpoint
candidates, IPv6 and the path of a link (§5.14); nodes with no IPv4 address and their alias (§5.15); the
directory (§5.16); ObjectPosition, RemoveObject, PeerInfo, CommsRequest and NotesHistory (§9.4, §9.8);
AtcStation and AtcRelay, the controllers' classes (§9.9); AtcAtis, a controller's ATIS text (§9.10);
segments (§7.5) behind capability bit 0; name kind 2 (§4.3); the extension tags 4 and 5 (§5.4); schema
version 2 of MemberList, MemberAnnounce and JoinResult.

## Abstract

JFP2 carries the real-time state of simulated aircraft and the supporting traffic of a shared
flight (identity, variables, events, flight plans, notes, weather, hub status) between simulator
clients and hubs over UDP. It replaces JoinFS's original wire protocol ("legacy"). A JFP2 datagram
has an 8-byte header on the common path. Each message class has its own schema version, negotiated
per neighbour, so classes evolve independently. Nodes that also speak legacy keep working with
nodes that do not, through hop-by-hop translation.

## Contents

1. [Introduction](#1-introduction)
2. [Protocol overview](#2-protocol-overview)
3. [Datagram format](#3-datagram-format)
4. [Data types](#4-data-types)
5. [Handshake and negotiation](#5-handshake-and-negotiation)
6. [Sessions and routing](#6-sessions-and-routing)
7. [Guaranteed delivery](#7-guaranteed-delivery)
8. [Relaying and translation](#8-relaying-and-translation)
9. [Message formats](#9-message-formats)
10. [Extending the protocol](#10-extending-the-protocol)
11. [Security considerations](#11-security-considerations)
12. [Interoperability](#12-interoperability)
- [Appendix A. Example datagrams](#appendix-a-example-datagrams)
- [Appendix B. Constants](#appendix-b-constants)
- [Appendix C. Change history](#appendix-c-change-history)
- [References](#references)

---

## 1. Introduction

### 1.1 Purpose and scope

This document specifies the datagram format of JFP2, its handshake and version negotiation, the
rules for sessions, routing, guaranteed delivery, relaying and translation, and the message formats
of release 1. It does not specify the legacy protocol (`../network-protocol.md`), the recording
file format (`../../recording/jfs-format.md`), or anything above the wire (simulator access, model
matching).

In release 1 JFP2 does not carry the session's membership: the mesh (Join, Pulse, Pathfinder, directory
messages) runs over legacy, and every JFP2 node therefore also speaks legacy (§2.4). Edition 2 carries
the membership and the directory (§5.9 to §5.16), so a node of edition 2 may speak no legacy at all; it
still speaks legacy to the nodes of earlier releases for as long as they exist. `roadmap.md` tracks
the retirement of legacy.

### 1.2 Requirements language

The key words "MUST", "MUST NOT", "REQUIRED", "SHOULD", "SHOULD NOT" and "MAY" are to be
interpreted as in RFC 2119 and RFC 8174 when, and only when, they appear in capitals.

### 1.3 Terminology

| Term | Meaning |
|---|---|
| Node | A running JoinFS instance: a simulator client or a hub. |
| Neighbour | A node this node exchanges datagrams with directly, without a relay. |
| Hop | One datagram transfer between two neighbours. |
| Session | The state two neighbours share once they have shaken hands: ids, agreed versions, health (§6). A session is with a neighbour, never end to end. |
| Origin, target | The node a message really comes from, and the node it is finally for. They differ from the sender and recipient of a hop when a relay is involved. |
| Relay | A node that passes a datagram from one neighbour to another (§8). |
| Hub | A node, often headless, that other nodes rendezvous through and that relays for them. |
| Class | A kind of message with one wire layout per schema version (§3.3). |
| Partition | A class number space: *application* or *internal* (§3.3). |
| Schema version | The version of one class's layout. Classes are versioned independently. |
| Capability | A bit in a 64-bit set, agreed per session, for behaviour that is not tied to one class (§5.6). |
| Name | The 8-byte reference to a node used on the wire (§4.3). |
| Legacy | JoinFS's original wire protocol, which is frozen. |
| Release 1 | The wire of JoinFS 26.6, defined by edition 1 of this document. |
| Non-member session | A verified session with a node that has not joined, limited in number and lifetime, that carries the join and the directory and nothing else (§5.9). Edition 2. |
| Alias | A kind-0 name made up for a node that has no IPv4 address, so that nodes of earlier releases can address it (§5.15). Edition 2. |
| Candidate | An endpoint a node can be tried at (§5.14). Edition 2. |

### 1.4 Conventions

- All multi-byte integers are **little-endian**, except the address inside a `WireEndPoint` (§4.4).
- Offsets and sizes are in bytes. "u8", "u16", "u32" and "u64" are unsigned; "i16" and "i32" are
  signed two's complement; "f32" and "f64" are IEEE 754.
- A table row gives the offset of a field within the structure the table describes.
- Section 10.2 collects every number space (flags, classes, tags, kinds, values) in one place.

---

## 2. Protocol overview

### 2.1 Components

- **Envelope** (§3): a minimal header on every datagram, 8 bytes for the common unreliable case, 12
  for guaranteed delivery, plus 16 when relayed.
- **Negotiation** (§5): a Hello/HelloAck handshake per neighbour. It yields, for each message class,
  the schema version both sides speak, and a set of agreed capabilities. The result is computed once
  and then only looked up.
- **Codecs** (§9): one encoder and decoder per (class, schema version). A new version of a class is
  a new codec; nothing else changes.

### 2.2 Sharing the socket with legacy

JFP2 and legacy share one UDP socket and port. Every JFP2 datagram starts with the magic byte
`0xFA`. A legacy datagram starts with `0x0B` (the low byte of its little-endian `0x520B` marker),
so the two never collide. A receiver MUST look at byte 0 before parsing anything else and hand the
datagram to the protocol that owns that value. A protocol after JFP2 takes another first byte.

### 2.3 Neighbours, sessions and hops

JFP2 is a property of each hop. Two neighbours that agree on a class speak JFP2 for it; the next
hop toward a node that speaks only legacy speaks legacy. A relay may therefore speak JFP2 on one
side and legacy on the other, and translates between them (§8). A message addressed beyond a relay
carries the origin and the target names (§3.5); the ids in the fixed header always name the
session of the hop (§3.1).

### 2.4 Protocol choice per peer and per message kind

The choice between JFP2 and legacy is made per peer and per kind of message, not per mesh:
- JFP2 is used for a kind when the next hop toward the peer (§6.3) has a verified session that
  agreed the class (§5.5).
- Everything else goes over legacy: kinds JFP2 does not carry (§9.6), peers that never answered a
  Hello, sessions that are not, or no longer, verified, and the membership traffic.
- The choice is re-evaluated whenever a peer's route or a session's state changes.

In release 1 every node speaks legacy, so falling back is always possible. In edition 2 a node MAY
speak JFP2 alone (a JFP2-only hub, a node with no IPv4 address); it joins and asks only over JFP2 and a
node of an earlier release cannot reach it directly (§5.12, §5.15). A node that does speak legacy joins
over JFP2 first and falls back to legacy after 2 s of silence (§5.12).

### 2.5 Evolution in brief

New fields and message kinds are added as new classes, new schema versions of a class, new
extension tags in the handshake, or capability-gated flags; never by changing the bytes of
something already released (§5.8, §10.1). Each of these is skipped, or not sent, by a node that
does not know it.

---

## 3. Datagram format

A datagram is: the fixed header (§3.1), the extensions its flags announce, in the order of §3.2,
then the payload. Release 1 has no trailer.

### 3.1 Fixed header (8 bytes)

| Offset | Size | Field | Notes |
|---|---|---|---|
| 0 | 1 | Magic | MUST be `0xFA`. |
| 1 | 1 | ProtoMajor | `2`. A receiver MUST drop a datagram with any other value, because nothing after this byte need look the same in a later major version. Hello and HelloAck always carry `2` (§5.8). |
| 2 | 1 | Flags | §3.2. |
| 3 | 2 | SenderId | u16: the sender's id for the session between the two nodes exchanging *this datagram*, assigned in the handshake (§5.1). |
| 5 | 2 | RecipientId | u16: the receiver's id for that session. A receiver finds the session by this id alone, never by source endpoint (§6.1). `0` while the sender does not know it yet, which is only the case in the first Hello to a neighbour. No session has id `0`. |
| 7 | 1 | Class | §3.3. |

### 3.2 Flags

| Bit | Name | Meaning |
|---|---|---|
| 0 | Guaranteed | The 4-byte guaranteed extension follows (§3.4). |
| 1 | Forwarded | The 16-byte forwarded extension follows (§3.5). |
| 2 | Coalesced | Reserved. |
| 3 | Internal | Class is in the internal partition. |
| 4–7 | — | Unassigned. |

The extensions follow the fixed header in flag-bit order: guaranteed, then forwarded.

**Rules.**
- A receiver MUST drop a datagram with any bit set other than Guaranteed, Forwarded and Internal,
  and SHOULD log it at network level. A flag may add a header extension or change the framing of
  the payload, so a receiver that ignored it would misparse everything after it.
- A sender MUST NOT set any other bit toward a neighbour with which the capability that defines
  that bit was not agreed (§5.6), and MUST NOT set one on Hello or HelloAck, before any agreement
  exists. A new flag is therefore always defined together with a capability.
- A relay that forwards a datagram byte for byte is a sender too: it MUST forward a datagram with
  such a bit only to a target that agreed the same capability.

### 3.3 Message classes

The class byte selects a message class within a partition. The Internal flag selects the partition.
Every value is permanently assigned: a number MUST NOT be reused or renumbered once released, and
new classes take the next unused number.

**Internal partition**

| Value | Class | Notes |
|---|---|---|
| 0 | Hello | §5.1 |
| 1 | HelloAck | §5.1 |
| 2 | Join | Edition 2, §5.10. Offered. |
| 3 | JoinResult | Edition 2, §5.10. Offered. |
| 4 | MemberList | Edition 2, §5.10. Offered. |
| 5 | MemberAnnounce | Edition 2, §5.11. Offered. |
| 6 | MemberLeave | Edition 2, §5.11. Offered. |
| 7 | RouteQuery | Edition 2, §5.13. Offered. |
| 8 | RouteAnswer | Edition 2, §5.13. Offered. |
| 9 | GuaranteedDone | The acknowledgement of §7.3. |

Hello, HelloAck and GuaranteedDone are never offered (§5.3): every node speaks them, always at
version 1. Join, JoinResult, MemberList, MemberAnnounce, MemberLeave, RouteQuery and RouteAnswer are offered, in the
internal partition, like any other class: a node sends them only on a session whose neighbour offered them.

**Application partition**

| Value | Class | Guaranteed? | Section |
|---|---|---|---|
| 0 | Position | no | 9.1 |
| 1 | Identity | no | 9.2 |
| 2 | VariableSync | no | 9.3 |
| 3 | Event | yes | 9.4 |
| 4 | FlightPlan | no | 9.4 |
| 5 | Notes | yes | 9.4 |
| 6 | Weather | no | 9.4 |
| 7 | Status | no | 9.4 |
| 8 | StatusRequest | no | 9.4 |
| 9 | WeatherReply | yes | 9.4 |
| 10 | HubList | no | Edition 2, 5.16 |
| 11 | UserListRequest | no | Edition 2, 5.16 |
| 12 | HubUser | no | Edition 2, 5.16 |
| 13 | UserPositionsRequest | no | Edition 2, 5.16 |
| 14 | UserPositions | no | Edition 2, 5.16 |
| 15 | Online | no | Edition 2, 5.16 |
| 16 | UserLookup | no | Edition 2, 5.16 |
| 17 | UserLookupAnswer | no | Edition 2, 5.16 |
| 18 | ObjectPosition | no | Edition 2, 9.4 |
| 19 | RemoveObject | yes | Edition 2, 9.4 |
| 20 | PeerInfo | no | Edition 2, 9.4 |
| 21 | CommsRequest | yes | Edition 2, 9.4 |
| 22 | NotesHistory | yes | Edition 2, 9.8 (may need segments, 7.5) |
| 23 | AtcStation | no | Edition 2, 9.9 |
| 24 | AtcRelay | yes | Edition 2, 9.9 |
| 25 | AtcAtis | no | Edition 2, 9.10 |
| 26–254 | — | | Unassigned. |
| 255 | Extended | | Reserved, never assigned. |

A sender MUST send only classes the receiver offered and the session agreed (§5.5). A message of
a class that was never agreed with the neighbour it arrives from MUST NOT be acknowledged or
delivered, so that its sender does not take it as delivered.

### 3.4 Guaranteed extension (4 bytes)

Present when the Guaranteed flag is set, after the fixed header.

| Offset | Size | Field |
|---|---|---|
| 0 | 2 | GuaranteedId |
| 2 | 1 | GuaranteedIndex |
| 3 | 1 | GuaranteedCount |

Release 1 sends index `0` and count `1`: a guaranteed message is one datagram. Edition 2 sends a count above `1` for the one
class that needs it (§7.5). Behaviour is in §7.

### 3.5 Forwarded extension (16 bytes)

Present when the Forwarded flag is set, after the guaranteed extension if there is one.

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | Origin: the name (§4.3) of the node the message really comes from |
| 8 | 8 | Target: the name of the node it is finally for |

Both fields are always present. Origin and Target are end to end. SenderId and RecipientId in the
fixed header stay hop-scoped, exactly as on a direct datagram: they name the session between the
two nodes that exchange this datagram. A relay rewrites those two ids, which sit at fixed offsets,
when it passes the datagram on, and MUST NOT rewrite the names. A receiver therefore finds the
neighbour's session by id and never guesses it from the source endpoint. Receiving rules are in §8.2.

### 3.6 Datagram size

No JFP2 datagram MAY exceed **1,200 bytes**: the minimum IPv6 MTU is 1,280, less 48 bytes of IPv6
and UDP headers, with room for a tunnel. Headers are at most 28 bytes (8 fixed, 4 guaranteed, 16
forwarded). Room is kept for 24 bytes of per-hop protection that a later edition may add (§11.3),
so every payload is at most **1,100 bytes**. The field limits of §9.7 guarantee this for every
class of release 1. A receiver MUST accept any size its buffer holds (a receive buffer of at least
16 KB) and MUST NOT check the 1,200-byte limit.

### 3.7 Datagrams a receiver drops

A receiver drops, and SHOULD log at network level, a datagram that:
- does not start with `0xFA` (it belongs to another protocol, §2.2);
- has a ProtoMajor other than `2`;
- has a flag bit it does not support (§3.2);
- names a session id it does not hold, other than a Hello (§6.1);
- is a Forwarded datagram whose Origin or Target it cannot resolve (§8.2). A guaranteed one MUST
  NOT be acknowledged, so its sender keeps retrying until its own limit (§7.1);
- is of a class not agreed with the neighbour (§3.3), or a guaranteed segment of several (§7.5).

A receiver MUST NOT stop reading the socket, and MUST NOT disturb any session, because of a
datagram it drops.

---

## 4. Data types

### 4.1 Numbers

Integers are little-endian. Floating-point values are IEEE 754, little-endian. A fixed-point i16 is
the value times 16384.

### 4.2 Text

A string is UTF-8 with a **u16 length prefix** (the length in bytes, without the prefix). Every
string field of every class has a byte limit (§9.7). A sender MUST cut a longer text to the limit
at a UTF-8 character boundary, never inside a character, so what it sends is valid UTF-8. A lone
UTF-16 surrogate, which is not text, is sent as U+FFFD. A receiver does not check limits: a
message is valid at any size that fits its datagram.

### 4.3 Names

Every reference to a node on the wire is a **name**: 8 bytes.

| Offset | Size | Field |
|---|---|---|
| 0 | 1 | Kind |
| 1 | 7 | Value, by kind |

| Kind | Value | Use in release 1 |
|---|---|---|
| 0 | Legacy node id: ip u32, port u16, local u8, the legacy header's layout | Sent and resolved |
| 1 | Random key, 56 bits, not all zero | Reserved |
| 2 | Key-pair id: the first 7 bytes of the SHA-256 of the node's public key | Reserved in release 1. Edition 2 uses it (§5.9, §5.15): a node states its key name beside its kind-0 name, and a node with no IPv4 address is known by it |
| 3–254 | — | Unassigned |
| 255 | Group name: `FF 00 00 00 00 00 00 00` is all members of the session | Reserved |

All zero is "no node". Two names are equal when their 8 bytes are equal, whatever the kind.

- **Which name a node writes for another.** The kind-0 name while that node has a legacy id,
  otherwise its key. Every member has a legacy id while legacy carries membership, so release 1
  writes kind 0 only. In edition 2 a node with no IPv4 address has a legacy id too, the alias of
  §5.15, and is written by it in the Origin and Target of a Forwarded datagram (and in a legacy
  message), so that a node released before edition 2, which resolves kind 0 only, can read it; a node
  of edition 2 resolves the alias to the same node as its key name, and takes a datagram whose Target is
  its key name or its alias as its own.
- **Comparing** needs no kind: a node consumes a forwarded datagram whose Target is one of its own
  names, and relays the others.
- **Resolving** (finding the node a name belongs to) is by kind 0 only, converted to the legacy
  node id; a kind-0 name whose ip is 0 resolves to no node. A node MUST skip, and MUST NOT guess
  at, names of other kinds. Where a name would have to be resolved and cannot be, the rules of §8.2
  and §5.7 apply.
- **Listing.** A node has one name per kind it has. Handshakes list all of them (§5.4).

### 4.4 WireEndPoint

How the wire writes an address and port.

| Offset | Size | Field |
|---|---|---|
| 0 | 1 | Family: `4` IPv4, `6` IPv6; others unassigned |
| 1 | 4 or 16 | Address, network byte order |
| 5 or 17 | 2 | Port, u16 little-endian |

The size follows from the family (7 or 19 bytes), so the container bounds it: a TLV's length, or a
u8 length before each entry in a list. A reader MUST ignore a value with an unassigned family or
shorter than its family needs, and MUST read a longer one up to the family's size. An IPv4-mapped
IPv6 address (what a dual-mode socket reports for an IPv4 peer) MUST be written as family 4, so one
peer never has two forms.

---

## 5. Handshake and negotiation

### 5.1 Hello and HelloAck

Hello and HelloAck are internal-partition classes 0 and 1. Their payload has the same shape:

| Field | Size | Notes |
|---|---|---|
| ProtoMajorMin | 1 | Lowest envelope version the sender speaks. |
| ProtoMajorMax | 1 | Highest. |
| Capabilities | 8 | u64 bitset (§5.6). |
| SelfAssignedId | 2 | The id the sender wants to be addressed by in this session. |
| Result | 1 | Meaningful only in HelloAck (§5.2). Zero in Hello. |
| OfferCount | 2 | Number of offers. |
| Offers | 4 × OfferCount | §5.3. |
| Extensions | rest | TLV records (§5.4). |

A node sends a Hello to the endpoint it currently reaches a peer on, for each peer the mesh knows
and does not reach through a relay. The reply goes to the UDP source of the Hello. Both messages
say who is speaking, in the `Names` extension: a Hello names its sender, and a HelloAck names the
node that actually answered. That tells the asker whether the peer it asked for, or another node
sharing the endpoint, replied.

The envelope of both carries ProtoMajor `2`, the Internal flag and no other, and no guaranteed or
forwarded extension.

### 5.2 Result

| Value | Meaning |
|---|---|
| 0 | Accepted |
| 1 | No compatible ProtoMajor |
| 2 | Not admitted: no session was created. A node in a session answers a stranger's Hello with it and a cookie (§5.9) |
| 3–255 | Unassigned |

A responder answers `0` when the asker's ProtoMajor range includes 2, and `1` when it does not.
Value `2` is sent by a node that admits members only, to a stranger (§5.9); release 1 never sends it.

A receiver MUST read any value other than `0` as **"no session now"**, whatever the reason: a later
edition may refuse for a reason this one does not know (too many sessions, not admitted), and that
says nothing about whether the sender speaks JFP2. The asker MUST NOT take such a peer for
legacy-only. It routes the peer through legacy meanwhile, as for any peer without a session, asks
again after the cooldown of §5.7, logs the value, and still reads the HelloAck's extensions.

### 5.3 Offers

An offer is 4 bytes: Partition u8 (`0` application, `1` internal), Class u8, MinVersion u8,
MaxVersion u8. It says: this node can encode and decode this class at every schema version from
Min to Max. A schema version is 1 to 255; `0` means "none".

An offer whose partition is neither `0` nor `1` belongs to a class space the receiver does not
know, and MUST be skipped; the offers after it are read as usual. Hello, HelloAck and
GuaranteedDone MUST NOT be offered.

### 5.4 Extensions (TLV)

The extension area is a sequence of records `(Tag u16, Length u16, Value)` after the offer list. It
lets the handshake grow without a new envelope version.

**Reading rules.**
- An unknown tag MUST be skipped by its length. A record whose length runs past the end of the
  datagram ends the area.
- A value shorter than its tag needs MUST be ignored.
- A value longer than its tag needs MUST be read up to the prefix the receiver knows, and the rest
  skipped. That is how a later edition extends a value.
- For a repeated tag the first copy counts. A list goes inside one value.
- Tags are appended and never reused.

**Registered tags**

| Tag | Name | In | Value |
|---|---|---|---|
| 1 | Names | Hello, HelloAck | The speaker's names (§4.3), 8 bytes each, preferred first. A reader takes whole names and skips a trailing remainder under 8 bytes. In a HelloAck, the names of the node that answered. REQUIRED: a handshake from which the receiver can resolve no name to a node it knows is ignored (§5.7). |
| 2 | Build | Hello, HelloAck | Text naming the speaker's build, for diagnostics and for counting which builds speak JFP2; `<version> <assembly name>`, for example `26.6.0 JoinFS-FS2024`. Printable ASCII (`0x20`–`0x7E`), at most 64 bytes: a sender cleans it to that, and a receiver cuts it to 64 bytes and drops every other character before using it. OPTIONAL. Nothing in the protocol depends on it. |
| 3 | ObservedEndPoint | HelloAck | A `WireEndPoint` (§4.4): the UDP source of the Hello being answered, as the responder received it (an IPv4-mapped address normalized). Every HelloAck carries it, refusals included. OPTIONAL for a reader. |
| 4 | Admission | Hello, HelloAck | Edition 2 (§5.9). In a Hello: empty, a stranger asking to be admitted; 16 bytes, the cookie it was given, echoed. In a HelloAck with `Result` 2: the 16-byte cookie. A value of 1 to 15 bytes is ignored; a longer one is read as its first 16 bytes. OPTIONAL. Release 1 skips the tag. |
| 5 | Candidates | Hello, HelloAck | Edition 2 (§5.14). The endpoints the speaker can be tried at, preferred first: a list of entries, each a length byte and a `WireEndPoint` (§4.4) of that length. At most 8 are read; an entry that cannot be read is skipped by its length. OPTIONAL. Release 1 skips the tag. |

An asker MUST count an `ObservedEndPoint` only from a HelloAck that answers its own Hello, from the
endpoint the Hello went to (§5.7), so that a datagram from elsewhere cannot plant an address.

### 5.5 Agreed versions

For each (partition, class) offered by either side:

```
lo = max(local.Min, remote.Min)
hi = min(local.Max, remote.Max)
agreed = hi >= lo ? hi : 0
```

`0` means "do not send this class to this neighbour". The result is kept per session in two flat
256-entry tables, one per partition. Every Hello and HelloAck, keepalives included, resolves again
from scratch. When the result for a class changes (the peer restarted as another build), anything
cached on the old agreement MUST be dropped, so that a class the peer no longer takes goes back to
legacy rather than to a hop that would drop it.

### 5.6 Capabilities

The capability field is a u64 bitset for behaviour not tied to one class's schema. The agreed set is
the bitwise AND of both sides' sets. **No bit is assigned in release 1**, and a node advertises
none. A bit is assigned together with the design that needs it, and with any flag it defines
(§3.2).

| Bit | Name | Edition | Meaning |
|---|---|---|---|
| 0 | Segments | 2 | A guaranteed message of a class that allows it MAY be sent to this neighbour in several segments (§7.5). |

### 5.7 Handshake procedure

**Asker.**
- Retry an unanswered Hello every **2 s**. After **5** attempts, mark the peer legacy-only and ask
  again after **30 s**, or at once if it sends a Hello itself.
- Keep one Hello outstanding per endpoint. Each Hello tells the node that answers which id to use
  for the asker, so two in flight to one endpoint would leave that node holding the wrong one.
- Match a HelloAck to the session by the id it is addressed to. It MUST name the node the Hello was
  for. If another node answers, that node owns the endpoint (§6.3) and the peer asked for is not
  there.
- A HelloAck with `Result` `0` and no resolvable name marks the peer legacy-only.
- On `Result` other than `0`: the session stops being verified, the answer's `Build` is remembered,
  and the peer is asked again after **30 s**, not sooner, even if it sends a Hello itself.
- A refusal counts only when it answers the asker's own Hello: it comes from the endpoint the Hello
  went to and its `Names` resolve to the peer asked. The id it is addressed to is 16 bits and could
  be guessed off the path, so any other refusal (from another source, naming another node or none)
  is logged and otherwise ignored. A node sharing the endpoint that refuses is not taken for the
  peer asked.

**Responder.**
- Ignore a Hello whose `Names` hold no name that resolves to a node the receiver knows from the
  membership layer. In release 1 membership comes from legacy, which always happens first, so a
  build that does not say who it is stays on legacy. In edition 2 a node in a session also knows the
  members it was told of over JFP2 (§5.10, §5.11). With several resolvable names, the speaker is
  the first that is a known peer.
- Ignore unknown extension tags.
- Remember the speaker's `Build` for the session, and forget it when a later handshake omits it.
- A Hello refreshes the receiver's view of the sender's id. It lets the receiver *decode* what the
  sender sends, but does not make the session usable for *sending*: only the answer to the
  receiver's own Hello proves that its datagrams reach that node.
- A responder MUST NOT answer a Hello from a node it does not know, not even statelessly, with one
  exception: a node in a session answers a Hello that carries an `Admission` extension, and only
  as §5.9 says (edition 2). A Hello without `Admission` from an unknown node is still ignored, so a
  release-1 node and a node outside a session stay silent to strangers.

### 5.8 Stability of the handshake

Hello and HelloAck are how every release, past and future, starts talking to every other. From
release 1 on, they never change:
- the envelope: ProtoMajor `2` (a constant of the handshake that stays `2` even if the envelope's
  major version moves), the Internal flag and no other, classes `0` and `1`;
- the payload's fixed fields and the offer list layout of §5.1.

Anything new goes into the extension area (§5.4). A future major version is reached by negotiating
it inside a ProtoMajor-2 Hello: a node that speaks 2 and 3 offers ProtoMajorMin `2` and Max `3`.
A receiver of this edition accepts and answers in 2. The major version is agreed per session, like
the capabilities, not per class: every later datagram of the session uses it, except Hello and
HelloAck (keepalives included), which always travel in ProtoMajor 2.

### 5.9 Admission of a stranger (edition 2)

Until edition 2 a node could start a JFP2 conversation only with a node it already knew from
legacy (§5.7). A node that has never met another (a joiner and the node it joins, a client and a hub
from its list) needs a first exchange that works with no state at the answering end and cannot be
used to attack a third party. It is the exchange below; the Hello and HelloAck keep the layout of
§5.1 and the envelope of §5.8, and the new things are the extension `Admission` (§5.4) and the
`Result` value 2 (§5.2).

**Asking.** The **stranger** sends a Hello whose `Names` hold its own names (preferred first) and
whose `Admission` is empty. It also sends its offers and build as for any Hello, which makes the
Hello at least as large as the answer. Its `SelfAssignedId` is the id it will be addressed by if it
is admitted; that id is not yet a session id, and a receiver of the answer finds the exchange by it.

**Challenge.** A node that is in a session (a hub is one) and receives a Hello with an `Admission`
extension answers with a HelloAck that has:
- `Result` 2, no offers, `SelfAssignedId` 0, the envelope's sender id 0 and its recipient id the
  Hello's `SelfAssignedId`;
- `Names`: the answering node's names; `ObservedEndPoint`: the UDP source of the Hello;
- `Admission`: a **cookie** of 16 bytes, `HMAC-SHA256(secret, source address, source port, context)`
  cut to 16 bytes. The address is 4 bytes for IPv4 (an IPv4-mapped IPv6 address counts as IPv4) or 16
  for IPv6, the port is big-endian, and the context is the first four names of the Hello, 8 bytes
  each, as sent. The secret is random, changes every **60 s**, and the previous one is still
  accepted, so a cookie is valid for 60 to 120 s.

The challenge keeps no state, is never larger than the Hello it answers (a Hello smaller than the
answer is ignored, which removes any amplification), and is rate-limited by one token bucket for the
node (10 per second, a burst of 20). A node outside a session answers nothing, and neither does a
release-1 node, which does not know the tag and ignores the Hello (§5.7).

**Echo.** The stranger takes the cookie only from a HelloAck with `Result` 2 that arrives from the
endpoint its Hello went to, is addressed to its id, and carries both a 16-byte cookie and an
`ObservedEndPoint`; any other such answer is ignored. It sends the same Hello again with `Admission`
set to the cookie, and `SelfAssignedId` unchanged. The answer to an echo may be another challenge
(the secret rotated twice, or the cookie was forged): the stranger takes its new cookie, at most
three Hellos in all, and then gives up. An unanswered Hello is repeated every **2 s** within the same
three.

**Admission.** A Hello whose cookie validates for its source and its names creates a **non-member
session** with the stranger, named by the first name it stated, and is answered with an ordinary
HelloAck (`Result` 0, offers, `Names`, `ObservedEndPoint`). The cookie shows that the stranger
receives at the endpoint it sends from, so the session is verified at once at both ends: the answering
node from the cookie, the stranger from the answer. A retransmitted echo answers again and refreshes
the stranger's id and endpoint. A Hello that carries an `Admission` is a stranger's whatever names it
states, even a name the receiver holds as a member: a member's keepalive never carries one, and a node
that restarted holds no session, so it can only ask as a stranger (§5.11, Rejoining).

**A non-member session** has the id space and the negotiation of any session, and these limits:
- It is never a next hop, never carries a Forwarded datagram, and `CanCarry` is false for every
  message kind. The classes it carries are Join and JoinResult (§5.10), and MemberList to a node that
  joined, and the ten classes of the directory (§5.16); every other datagram on it is dropped.
- At most **256** are open at once; a Hello that would open a 257th is ignored (edition 2 first said 32; a hub that
  is polled for its directory by every node that lists it needs more).
- It ends **60 s** after it was opened, at both ends, unless a Join (§5.10) makes it the member
  session. A keepalive does not extend it.

### 5.10 Joining over JFP2 (edition 2)

Until edition 2 only legacy made a node a member (§5.7). A node that holds a non-member session
(§5.9) becomes a member with **Join**, and is answered with **JoinResult** and told of the members with
**MemberList**. All three are internal classes (partition 1) at version 1, offered in Hello and used only
on a session where the neighbour offered them. None is guaranteed: the joiner repeats Join, and the
admitting node answers every copy in full. They travel on the session between the two nodes, never
Forwarded.

**Join** (class 2), joiner to admitting node, on the non-member session. Payload, 33 bytes:

| Field | Size | Notes |
|---|---|---|
| Flags | 1 | Bit 0: `Proof` is present. Other bits are zero and ignored. |
| Proof | 32 | `HMAC-SHA256(key, data)` when bit 0 is set, else zeros. `key` is the session's password hash as 4 bytes little-endian; `data` is the ASCII text `JFP2 Join`, then the 16-byte cookie the session was admitted with (§5.9), then the 8-byte name the joiner stated first in its Hello. |

The password hash itself never travels. The proof is bound to the cookie and the name, so a captured Join
proves nothing in another session.

**Judging.** The admitting node honours a Join only from the endpoint its cookie proved, and only while it
is in a session that takes joiners; a node in no session, or whose session takes no joiners, ignores it, as
a legacy node ignores a legacy Join. Otherwise it answers JoinResult, in this order:
1. the session has a password and `Proof` is absent or not the proof the node computes: `PasswordRequired`;
2. the session requires a login (an email and password, which JFP2 does not carry): `LoginRequired`;
3. otherwise `Accepted`. A node that already has the joiner as a member, whatever name it joined by, is
   not added twice, and a device that holds as many nodes as the legacy limit (32) is ignored, as legacy
   ignores it.

**JoinResult** (class 3), admitting node to joiner. Schema version 1, or version 2 when both ends offered it (§5.15),
which adds the joiner's alias. Payload of version 1, 6 bytes:

| Field | Size | Notes |
|---|---|---|
| Result | 1 | 0 `Accepted`, 1 `PasswordRequired`, 2 `LoginRequired`. Any other value is a refusal. |
| Suid | 4 | u32 little-endian: the session's id when accepted, else 0. |
| ListSegments | 1 | How many MemberList datagrams follow when accepted. |

Version 2 appends **Alias**, 8 bytes: a name (§4.3), or all zero when there is none (§5.15).

**MemberList** (class 4), admitting node to a member that just joined: the members it knows other than the
joiner and itself, split into datagrams of at most 1,000 bytes of entries. The schema is version 1, or version 2
when both ends offered it (§5.14), which adds the member's candidates to each entry. Payload:

| Field | Size | Notes |
|---|---|---|
| Index | 1 | 0-based, below `ListSegments`. |
| EntryCount | 1 | Entries in this datagram. |
| Entries | | `EntryCount` of the entry below. |

An entry is `NameCount` u8 (1 to 4, the member's names, preferred first), that many names of 8 bytes
(§4.3), `EndPointLength` u8, and a `WireEndPoint` (§4.4) of that length: where the admitting node reaches
the member. A reader skips an entry whose first name is not valid or whose endpoint it cannot read (the
lengths tell where the next entry begins), and takes an entry cut short as the end of the list.

**The member session.** When the node accepts, it turns the non-member session into the member session
for the joiner: the same ids, the same endpoint, still verified, and the 60 s lifetime of §5.9 no longer
applies. The joiner does the same on reading an `Accepted` JoinResult. Both then hold the other as a
neighbour with a verified session (§6): the joiner is a **member**, and no legacy datagram is exchanged with it.
From then on the keepalive of §6.2 keeps the neighbour, and the members reached through it, in the
session: a Hello or HelloAck from it renews their expiry (30 s) as a Pulse does for a legacy member.

**Repeating.** The joiner repeats Join every **2 s**, at most **5** times, until it holds a JoinResult and the
`ListSegments` MemberList datagrams it announced; a refusal ends the attempt. A Join on a session that is
already a member session is answered again in full (JoinResult, then every MemberList), so a lost answer costs
one repeat. A joiner that hears nothing for **15 s** gives up. MemberList datagrams that arrive before the
JoinResult are kept until it comes.

**What the joiner learns.** Each listed member becomes a peer that is **reached through the admitting node**
(§6.3, item 2) until a direct link exists: the datagrams for it go to the admitting node, Forwarded
(§8). A member the joiner knows already, by any of its names, is left as it is. How the other members learn of
the joiner (MemberAnnounce) and of a departure (MemberLeave) is §5.11.

### 5.11 Members joining and leaving (edition 2)

A member reached through a neighbour (§5.10) is kept as long as that neighbour keeps answering (its
Hello or HelloAck renews the member, §5.10) and until a MemberLeave names it. Both classes are
internal, version 1, offered in Hello, unreliable and never Forwarded, and travel on the member
session between two neighbours. Neither is repeated: a lost one costs the member's expiry (30 s).

**MemberAnnounce** (class 5), from the node that admitted a member to every other neighbour of it
that is a member and offered the class. Payload: one member entry exactly as MemberList (§5.10)
has it, in the schema version agreed with the neighbour (§5.14): `NameCount` u8 (1 to 4), the names (8 bytes each), `EndPointLength` u8, a `WireEndPoint`. A
receiver that holds the member by none of its names adds it, reached through the sender (as a
MemberList entry is); one it holds is left as it is. An entry it cannot use (§5.10) is skipped. A node
announces a joiner only when it adds it: a repeated Join, or the Join of a member it still holds
(Rejoining below), is not announced.

**MemberLeave** (class 6), sent by a node that leaves the session, to every neighbour that is a member and
offered the class, naming itself by the first name it stated; and by a node that stops holding a
member, whether by expiry or by a MemberLeave, to every other such neighbour. Payload: one name, 8 bytes
(§4.3). A receiver acts only on a member it holds that is either its neighbour and the sender (it
leaves itself), or is reached through the sender; any other MemberLeave is ignored. It drops the member
as for an expiry, which makes it announce the departure to its own neighbours in turn; a member it no
longer holds is not announced twice.

**Rejoining.** A node that restarts within the 30 s expiry is still a member at its admitting node,
with a session whose ids it has forgotten. It asks as a stranger (§5.9), and the admitting node answers
it as one, whatever it holds. On a Join that is judged `Accepted` for a name it holds as a member, the
admitting node replaces the member session by the new one, takes the endpoint the cookie proved as the
member's, holds it as its neighbour (no longer reached through another node), renews its expiry, does
not announce it again, and answers in full (§5.10). A node it holds as a member by another name
(an alias) is the same member.

### 5.12 Choosing JFP2 or legacy to join (edition 2)

What a node does to join the node at an address is the joiner's policy and puts nothing on the
wire that §5.9 and §5.10 do not. It asks as a stranger first. If no HelloAck of any kind (a cookie
or an answer) arrives within **2 s** of the first Hello, or the JFP2 join fails for a reason other than
a refusal (the node takes no Join, or a Join gets no answer within the limits of §5.10), it sends the
legacy Join to the same address instead and forgets the JFP2 join; a refusal by JoinResult is final
and is never retried over legacy. It remembers the address as legacy-only for **1 hour**, and
joins it over legacy at once in that time. A node that speaks both protocols admits a legacy Join like
any other, as a member linked over legacy. A node released before edition 2 ignores the stranger's Hello (§5.9)
and so costs the 2 s once.

### 5.13 Members that speak another protocol, and finding a relay (edition 2)

A session can hold members that speak JFP2 only (they joined over §5.10) and members that speak legacy
only (a node released before edition 2, or one that fell back to legacy, §5.12). A node that has both
kinds of neighbour keeps each kind informed in that neighbour's own words, and carries the traffic
between them (§8.4). Nothing here puts a legacy message on a JFP2 link or the other way round.

**Telling each side.** A node that adds a member with no legacy link (a joiner it admitted, or a
member of a MemberList or MemberAnnounce) tells the neighbours it has a legacy link with by legacy's
AddNode, so that a released node knows the member exists; its datagrams for the member then arrive at
this node. A node that first hears directly of a member over legacy (a legacy joiner, which sends it
a Join or a Pulse) tells its JFP2 neighbours by MemberAnnounce (§5.11), as it tells its legacy
neighbours by AddNode. When a member with no legacy link leaves, expires or is told to be gone, the node
tells the legacy neighbours with a legacy Leave sent in the member's name (the Forward flag set and the
member's legacy id as sender), since the member cannot say it to them; a member with a legacy link that is
gone is told to the JFP2 neighbours by MemberLeave (§5.11). A member with no legacy id is left out
of every legacy message.

**Liveness.** A legacy neighbour keeps a member by the pulses it sends it. A member with no legacy link
cannot answer them, so a node that is a verified neighbour of the member (§6.2) answers a legacy
Pulse addressed to it itself, with a PulseResponse in the member's name (the Forward flag set, the member's legacy
id as sender), and does not carry the pulse on. The round trip it measures is the one to the relay.

**RouteQuery** (class 7) and **RouteAnswer** (class 8) are the JFP2 counterpart of legacy's Pathfinder
and PathfinderResponse. Both are internal, version 1, offered in Hello, unreliable, never Forwarded, and
travel on the member session between two neighbours. The payload of both is the same:

| Field | Size | Notes |
|---|---|---|
| Count | 1 | At most 100; a greater count is a datagram to ignore. |
| Names | 8 × Count | A name that is not valid is skipped. |

A node sends a RouteQuery to every neighbour that is a member, **every 5 s**, with the names of the members
that have no legacy link and that it has no direct link to, except those a neighbour confirmed (below) within
the last 10 s. A neighbour answers with a RouteAnswer naming those of them that it reaches directly itself
(no relay is involved in reaching them, whatever the protocol) and for which its relay budget (§8.5) has
room, using the names as they were asked; it answers nothing when there are none. A query never names the
asker, and an answer never names its sender.

A RouteAnswer from the neighbour a member is already reached through confirms that route. One from another
neighbour replaces the route (datagrams for the member go through that neighbour, and the member lives for
another 30 s, §5.10) when the member has no route that works: the neighbour it is reached through has not
confirmed it for **15 s** (counted from the time the member was first asked about, when it never did), or
the member was left without a route because the node it was reached through is gone. A node does not leave a
route that works for another that answers, so a route never flips between two neighbours that both reach the
member. One hop, as with Pathfinder: the member is reached through a neighbour of the asker or not at all.

### 5.14 Endpoint candidates and the path of a link (edition 2)

A node can be reached at more than one endpoint: an IPv4 address and a global IPv6 address, a public
IPv4 address and a LAN one. Legacy names a node by its IPv4 address alone; JFP2 lets a node say where else it
is, tries those places, and keeps the link on the best one that answers. Nothing here is carried by legacy,
which is never handed an IPv6 endpoint.

**Candidates.** The extension `Candidates` (§5.4, tag 5) lists the endpoints the speaker can be tried at,
preferred first: its global IPv6 addresses (2000::/3, stable addresses before temporary ones, at most 4), its public
IPv4 address, its LAN IPv4 address, each with the port of its socket. A node that has candidates states them in every
Hello and HelloAck it sends, keepalives included, so a change reaches its neighbours within a keepalive (§6.2); it
leaves them out of the challenge of §5.9, which keeps that answer small. A node that reads them takes what it read last
from that speaker as the speaker's list, and keeps only the entries another host could reach: not a port of 0, not an
IPv4 loopback, unspecified, multicast or link-local address, and an IPv6 address only in 2000::/3. A node that has none
states none; a reader then has only the endpoint the member was registered at.

**In member entries.** MemberList and MemberAnnounce (§5.10, §5.11) offer schema versions 1 and 2. Version 2 adds, after
the `WireEndPoint` of an entry, `CandidateCount` u8 and that many candidates, each a length byte and a `WireEndPoint`
(at most 8 are read; an entry cut short ends the list where it is cut). The members a joiner learns of come with the
places it can try them at, and the admitting node states those it was told in the member's own Hello or Join.

**Joining a node that has several addresses** (a host name with an A and an AAAA record). The joiner of §5.12 asks all of
the addresses as a stranger (§5.9): the IPv6 ones at once, the IPv4 ones **250 ms** later when there is an IPv6 one,
and the first to admit it is the one it joins; the conversations with the others end. A node with no IPv6 address of its
own asks the IPv4 ones only. The legacy Join of §5.12 goes to the IPv4 address, and a node with none has no fallback.

**Reaching a member directly.** The Hellos of §6.3 go to every candidate of the member and to the endpoint it was
registered at, the IPv6 ones first and the IPv4 ones 250 ms later when there is an IPv6 one; the first to answer is
the member's endpoint (the node named in the HelloAck is still the one asked for, §5.7). A node with no IPv6 address
of its own does not send to an IPv6 candidate, and an IPv4 candidate in a private, shared (100.64.0.0/10) or link-local
range is tried only by a node on the same /24, since it names a device of someone else's network. The endpoint a member
was registered at is always tried.

**A host with several IPv6 addresses** answers from its preferred one, not the one it was asked at (UDP has no
connection, and an interface can have a SLAAC and a DHCPv6 address). The stranger of §5.9 therefore takes the answer
to its first Hello from any address of the same /64 and the same port, goes on at that address (the echo, the Join and
the session are there), and the other addresses of the join are given up for it.

**Preference.** Between two nodes that both have IPv6, the link is verified on IPv6 whenever IPv6 answers, and IPv4 is
the fallback:
- A link on IPv4 sends a Hello to the member's IPv6 candidates every **60 s**, and moves to the first that answers.
- A link on IPv6 that has not been answered for **15 s** (§6.2) moves to IPv4, and the member's IPv6 is not used
  for **60 s**; the 60 s are counted from the move, and the probe above resumes after them.
- A HelloAck from an endpoint the link is not on moves it only from IPv4 to IPv6, when the member's IPv6 is not held off.
  Any other (the same node on the other family, a straggler of an earlier round) is read as a sign of life and moves
  nothing, so a link never flips between the two because datagrams happen to arrive on both.
- Only a member with no legacy link has candidates that matter. A member with a legacy link stays where legacy has it.

### 5.15 Nodes with no IPv4 address (edition 2)

A node that has no IPv4 address (its socket serves IPv6 only, or the machine has no IPv4 address) cannot
be named by a kind-0 name, which is an IPv4 address, a port and a LAN octet, and nodes released before
edition 2 can name nothing else. Such a node is known by its **key name** (kind 2, §4.3): it states it as
its only name in every Hello, HelloAck and stranger's Hello (§5.9), and the node that admits it (§5.10)
holds it as one peer under that name. It states no IPv4 candidate (§5.14), asks no IPv4 address when
it joins and sends nothing to an IPv4 address; a host name it dials gives it the host's IPv6 addresses only.

**The alias.** So that nodes that speak legacy can see the node, the node that admitted it gives it an
**alias**: a kind-0 name made of the admitting node's own public IPv4 address and port and a LAN octet that
no member of the session and not the admitting node itself uses (octets 1 to 250, chosen from the joiner's key name so that a
node that joins again, or the same hub after a restart, gets the same alias). It is the admitting node's
own address, so a datagram a legacy node sends to the alias arrives at the admitting node, and no
datagram goes to a third party. An admitting node with no IPv4 address of its own gives none, and the node is
not seen by legacy nodes. The alias is carried in three places and nowhere else:
- **JoinResult version 2** (§5.10, Appendix A.15) tells the joiner its alias. A joiner that offers version 1 only
  is admitted all the same; it does not learn the alias, and nothing else changes.
- **Member entries** (MemberList, MemberAnnounce, §5.10, §5.11) list the member's names: the key name first, then the alias.
  A node that reads an entry holds both names as one peer (the second is an alias of the first).
- **Legacy messages** (AddNode, the member list of a legacy JoinReply, Leave, the sender of a relayed message) name the node
  by its alias, and give the port of the alias, which is the admitting node's own, for a member whose endpoint is an IPv6 one (§5.13).

**What the node does not do.** It does not use the alias as a name of its own: it states its key name, and
the admitting node writes the alias where a legacy node reads the name (the Origin of a datagram it passes on, the sender of a message it
translates). It does take a datagram whose Target is its alias as its own (§4.3).

**Seen by a legacy node.** The alias is announced to the members that have a legacy link by AddNode, as any member with no
legacy link is (§5.13); the admitting node answers the legacy Pulse and Pathfinder for it in its name (§5.13) and carries the
application messages between them (§8.4). A legacy node sees the node as a peer reached through the admitting node, as it sees a
node behind CGNAT. A legacy node on the admitting node's LAN guesses a LAN address from the alias, gets no answer and
asks Pathfinder, which the admitting node answers: the traffic goes through it, where it has to go. When the admitting node
leaves, the node stays a member through its other links, but the alias still names the admitting node's address: a legacy
node loses the member when its pulses go unanswered, unless another member that reaches the node answers its Pathfinder.

**Reaching the others.** A node with no IPv4 address reaches a member that has IPv6 directly (§5.14) and any other member
through a neighbour that has both families, found by RouteQuery (§5.13) like any member that is not reached directly. A
member with IPv4 only is not tried at its IPv4 endpoints, and is found through a neighbour as above.

---

### 5.16 The directory over JFP2 (edition 2)

The hub directory is what a node asks a hub: its status, the hubs it knows, its users and their positions, who is
online, and where a user is. Until edition 2 it was legacy messages sent to a hub's endpoint, so a node with no IPv4
address could not ask, and a hub with no kind-0 name could not be listed. The directory is now ten application classes,
Status and StatusRequest (§9.4) and the eight below, between a node and a hub that need not be members of one session.

| Class | Name | Body (version 1) |
|---|---|---|
| 10 | HubList | `Count` u8, then the entries: `Name` (8 bytes), `Port` u16, `CandidateCount` u8, and the candidates |
| 11 | UserListRequest | one reserved byte, 0 |
| 12 | HubUser | `Guid` 16, `Flags` u8 (Atc 1, Ifr 2), string `Nickname`, `Frequency` u16, `Latitude` f32, `Longitude` f32, `Altitude` u16, `Speed` u16, `Squawk` u16, `Level` u8, `Range` u8, `Heading` u16, then the strings `Callsign`, `IcaoType`, `Departure`, `Destination`, `Rules`, `Route`, `Remarks`, `Alternate`, `FlightSpeed`, `FlightAltitude`, `Registration`, `IcaoAirline`, `FlightNumber` |
| 13 | UserPositionsRequest | one reserved byte, 0 |
| 14 | UserPositions | `Count` u8, then per user `Guid` 16, `Latitude` f32, `Longitude` f32, `Altitude` u16, `Speed` u16, `Squawk` u16, `Heading` u16 (32 bytes) |
| 15 | Online | `Uuid` u32 |
| 16 | UserLookup | `Uuid` u32 |
| 17 | UserLookupAnswer | `Uuid` u32, `Name` (8 bytes), `Port` u16, `CandidateCount` u8, and the candidates |

All are version 1, unreliable and offered like any application class (§5.3); a lost request is asked again by the asker's
own timers, so none needs guaranteed delivery. Integers are little-endian (§4.1). The strings of HubUser have the limits
of §9.7. A **candidate** is a length byte and a `WireEndPoint` (§4.4), as in a member entry (§5.14): a reader skips one of a
family it does not know by its length, and keeps at most 8. A HubList message holds at most 1,000 bytes of entries (a sender puts
8 in one, at most 5 endpoints each) and a UserPositions message at most 34 users; a longer list is sent as several messages, and a
reader treats each as the whole of what it says.

**The link.** The directory is carried on a non-member session (§5.9), and on the member session of two nodes that are
members of one session. A non-member session carries these ten classes and, besides the handshake and the join of §5.10, nothing
else: any other class on it is dropped. Their datagrams are never Forwarded. A node answers on the session that carries the
request, to the endpoint the request came from; the sender of the message is the name the asker stated first (§5.9).

**Asking.** A node asks a hub that is not a member of the same session by opening a non-member session with it (§5.9) and
sending the request over it. It holds a request, the newest of each class, for as long as the session takes to open. A node
that holds the session already sends at once; a session lives 60 s (§5.9), so a hub polled every minute or less is asked
over the one session. A node that is a member of the hub's session asks over the member session. An address that does not
open a session within **2 s** (a released hub ignores the Hello of a stranger, §5.7) is asked over legacy and remembered for 1 hour,
as a join to it is (§5.12): the request waits in the node at most 2 s, once. Legacy cannot reach an IPv6 endpoint, so a request to
one is held for 7 s and then dropped, and the address is not remembered.

**Hub lists.** A HubList entry names a hub by its first name (its kind-0 name when it has an IPv4 address, else its key name) and
the endpoints it was reached at, global IPv6 first. A node that reads one asks each hub it does not know for its status at the first
endpoint it can use (an IPv6 one needs an IPv6 address of its own, a node with no IPv4 address uses no IPv4 one) and keeps all of
them as the hub's endpoints. A hub it can use none of is kept and shown as unreachable from this node, never left out, so that the
pilot is told why a hub is not there. The legacy HubList names only the hubs that have a kind-0 name, by it and the port, and no
candidates: a hub known by its key name alone is not in it, and a hub with an IPv4 address appears in it as before (S9).

**Choosing the endpoint.** A hub is asked at the endpoint it answered at, and joined at all of them, IPv6 first (§5.14). An online hub
is asked now and then (every fourth time) at its preferred endpoint if that is another, and moves to it when it answers there; an
offline hub is asked at its endpoints in turn.

**Lookups.** A hub that receives an Online or a StatusRequest from a node records the user id with the node's first name, the port
and the endpoint it came from. It answers a UserLookup with them: the name, the port and the endpoint as the single candidate, so that
a node with no IPv4 address, which has no kind-0 name to be found by, is found by its endpoint (S9).

**Bans.** A node drops every datagram of any protocol from a banned address before its protocol sees it. An IPv6 entry bans its
/64, because a host has the whole network of its router to use.

---

## 6. Sessions and routing

### 6.1 Session binding

A session is with a neighbour. It is bound to the node name the peer stated in the handshake, and
never to the endpoint a datagram came from: two nodes can share one public endpoint (a hub and a
client behind one router that forwards a port to the hub, both known by the same public IP and
port), and a source address cannot tell them apart. A receiver MUST match a datagram to a session by
the two ids in the header. Ids are random, not sequential, so a datagram meant for another node
cannot match a session by coincidence.

### 6.2 Verification and keepalive

A session becomes usable for sending when the asker's own Hello is answered by the right node.
Afterwards a keepalive Hello goes to the verified endpoint every **5 s**; the answer MUST name the
same node. A session that has not been answered for **15 s**, whose endpoint is now answered by
another node (the network steers it elsewhere), or whose route moved, stops being verified, and the
peer falls back to legacy until it is verified again. A peer that restarts, or forgets its sessions,
is recovered by the next keepalive: a Hello always refreshes the receiver's view of the sender's id,
and the ack refreshes the asker's.

A keepalive is a full Hello, with the full offer list, deliberately: every Hello and HelloAck
resolves the agreement again (§5.5), so a peer that restarted as another build is noticed within one
keepalive.

A node whose replies are steered to another node cannot verify the path back, so that direction
stays on legacy.

### 6.3 Next hop

JFP2 datagrams for a peer go to the first of these that has a verified session:
1. the peer itself, if it answered the Hello at the endpoint it is currently reached on;
2. the relay the mesh routes the peer through;
3. another node that answered at the peer's own endpoint: the peer shares the endpoint and is
   behind that node.

The datagram is unaddressed when the hop is the peer itself, and Forwarded (§3.5) otherwise. If none
applies, legacy carries everything for the peer.

**Direct links (edition 2).** A member with no legacy link that is reached through a relay (§5.10, §5.13) is not
left there: its neighbour-to-be sends it a Hello at its own endpoint (the one its MemberList or MemberAnnounce entry
gave), up to 3 times, 2 s apart, and again a minute after the last of them, for as long as it is reached through a relay.
Each of the two does it when it learns of the other, which is what opens a home router to the other's datagrams.
The Hello is an ordinary one (§5.7, no `Admission`), answered by a node that holds the sender as a member. A
HelloAck that verifies the session at the member's own endpoint makes the member a direct neighbour: item 1
above applies, and the member is no longer reached through the relay. A route a RouteAnswer (§5.13) gives never
replaces a verified direct link. If the direct session stops being answered (§6.2) the member is reached through no
one until a neighbour answers a RouteQuery for it, then through that neighbour; it is probed again as above. A
member that has a legacy link keeps the route legacy gives it.

### 6.4 Peers without JFP2

A peer that never answers a Hello, or answers without a resolvable name, is legacy-only. One that
refuses a session (`Result` not `0`) has no session for now (§5.2). Everything to either goes
through legacy, unless a neighbour that does speak JFP2 carries its traffic (§6.3), in which case
that neighbour translates (§8.4). A node MUST NOT assume any JFP2 capability beyond what
negotiation established.

---

## 7. Guaranteed delivery

A guaranteed message is acknowledged and retransmitted. JFP2 has no other reliability model: no
ordering, no streams, no congestion control.

### 7.1 Sending

The sender retransmits every **2 s** until the message is acknowledged, and gives up after
**180 s**. Each attempt goes through the target's next hop as it is then (§6.3), so a route change,
or a session that is demoted and verified again, does not strand the message. While JFP2 has no
hop to the target that agreed the message's schema version, the message waits; it is never handed
to legacy.

### 7.2 Ids

A guaranteed id is unique per **(origin, final target)** within the 30 s duplicate window. One
message to several targets MAY share one id, as legacy broadcasts do.
- A node takes the ids of its own messages from one counter, which counts up from a start taken
  from the clock, so that a node that restarts does not reuse the ids its peers still remember.
- An id is never `0`. Inside a node, `0` means "no origin id".
- A relay that re-sends a message on its origin's behalf MUST keep the origin's id; it MUST NOT take
  one from its own counter. The final target deduplicates by the origin's ids, where one of the
  relay's could collide with one the origin used for another message.
- Pending segments are kept per (origin, final target, id, index), since a relay holds ids it did
  not choose.

### 7.3 Receiving and acknowledging

The receiver answers every guaranteed datagram, duplicates included, with an internal
`GuaranteedDone` (class 9) whose payload is the u16 id and the u8 index of the segment it
acknowledges: always 3 bytes. A shorter payload acknowledges nothing. The receiver delivers the
message only the first time: ids are remembered for **30 s** for duplicate suppression, keyed by
(origin, id), the origin being the true sender; reassembly is keyed the same way.

### 7.4 Acknowledgements through a relay

When the acknowledged datagram arrived relayed, the `GuaranteedDone` MUST itself be sent
Forwarded, with Origin = the acknowledging node and Target = the true sender, so that it travels
back through the relay end to end. A plain `GuaranteedDone` comes only from the neighbour that was
the final target of the sender's own message. Either way an ack names both ends, and the sender
clears exactly the pending segment of that (origin, final target, id, index): never another
target's copy, nor another origin's message with the same id.

A relay that translates (§8.4) also:
- deduplicates and reassembles per (origin, final target, id), so that one origin's message for two
  targets under one id reaches both;
- acknowledges upstream itself, with a Forwarded `GuaranteedDone` whose origin is the final target
  and whose target is the original sender;
- when re-sending in JFP2, keeps the origin's id and consumes the downstream ack, which names the
  origin and the target exactly; every other Forwarded ack it passes on.

### 7.5 Segments

The fields allow a message of up to 255 segments of 1,100 payload bytes. Release 1 sends none.
Edition 2 sends them for the one class that is larger than a datagram, NotesHistory (§9.8), and only to
a neighbour that agreed the Segments capability (§5.6).

- **Sending.** The payload is cut into segments of 1,100 bytes, the last one shorter. Every segment has the
  same GuaranteedId and GuaranteedCount (2 to 255) and its own GuaranteedIndex (0 to count − 1), and is
  pending, resent every 2 s, acknowledged and given up (§7.1) on its own. A message is sent in segments only
  to a *direct* neighbour that agreed the capability; to any other target, relayed or of a build that did not
  agree it, the sender sends the notes of a history one by one (§9.8). A relay therefore never meets a segment
  it must translate: one it meets for another node is passed on like any other Forwarded datagram (§8.3), and one
  it would have to translate is dropped and not acknowledged.
- **Receiving.** A segment is acknowledged when it is kept (§7.3 applies to its index), a duplicate again. The
  receiver holds the segments of a message until the last one arrives, then delivers the message once. Duplicates
  are suppressed on the completed message by (origin, id), never per segment. It keeps at most 8 messages in
  pieces for 180 s, and drops without acknowledging a segment beyond that, one whose count differs from the
  count of the first segment of its message, and one whose index is not below its count.
- **Not agreed.** A receiver that gets a datagram with count above 1 for a class that does not allow segments, or from
  a neighbour that did not agree the capability, MUST drop it and MUST NOT acknowledge it, so that its sender does
  not take a message that was never delivered as delivered.

---

## 8. Relaying and translation

### 8.1 Origination

A node sends to a peer it does not reach directly through the neighbour that carries that peer's
traffic (§6.3), in the schema agreed with that neighbour, as a Forwarded datagram. It does not need
to know whether the final target speaks JFP2: the relay either forwards or translates.

### 8.2 Receiving a Forwarded datagram

The rule is identical on every node.
- **Target is one of my names:** consume it, attributing it to Origin and decoding it with the
  schema agreed with the neighbour it came from.
- **Otherwise relay it**, but only if Target is a *direct* neighbour (no relay involved in reaching
  it) and the relay budget (§8.5) allows it. That caps relaying at one hop.
- **A name it cannot resolve** (§4.3): the Origin of a datagram it consumes, or the Origin or Target
  of one it would relay. The datagram MUST be dropped, and a guaranteed one MUST NOT be
  acknowledged.

Origin and Target are both always present. A single field whose meaning flips by direction was
rejected: in neither role would it equal the receiver's own name, so a node could not tell "relay
further" from "consume".

### 8.3 Forwarding

If the target has a verified session with the relay and agreed the **same schema version** for the
class as the sender's hop used (or the datagram is internal), the relay forwards the bytes with the
two hop ids rewritten.

### 8.4 Translation

Otherwise the relay decodes the message and re-sends it in the target's own terms. This makes the
translation path a per-hop version adapter as well as a protocol bridge.
- **The target agreed a different version of the class:** the relay decodes with the sender's
  version and encodes with the target's. A Position goes out only after its object's Identity
  (§9.2), so a relay that forwards an Identity byte for byte also decodes it, and remembers that the
  target has it. A guaranteed message is acknowledged upstream in the target's name and re-sent
  under the origin's id; the target's ack, addressed to the origin, ends at the relay (§7.4).
- **The target does not speak JFP2 for that class:** the relay decodes the message into its
  canonical form and sends it with whichever protocol reaches the target, keeping the true sender.
  - Over legacy, the original sender goes in the header with the Forward flag set, which is what a
    legacy receiver expects from a relayed message.
  - Identity is not forwarded as a message of its own: it updates a per-object cache that the legacy
    encoding inlines into the next position.
  - A guaranteed message is delivered hop by hop. The relay acknowledges upstream in JFP2, with a
    Forwarded `GuaranteedDone` in the target's name, then sends a legacy guaranteed message
    downstream with legacy's own ids and consumes the legacy acknowledgement itself. An upstream
    retransmission is acknowledged again but not sent downstream a second time: the relay remembers
    the (origin, target, id) triples it translated.
- **Legacy to JFP2.** In release 1 every JFP2 node understood legacy, so a legacy relay carried a
  message for any neighbour unchanged. A neighbour with no legacy link (§5.10, §5.13) is not sent a legacy
  datagram: when a legacy datagram addressed to one arrives from a legacy neighbour (the relay budget
  allowing it, and only when it was not itself relayed), the relay decodes the message into its canonical
  form and sends it over JFP2 as a Forwarded datagram, keeping the true sender as Origin. Pulse is answered
  by the relay itself (§5.13). A guaranteed message is acknowledged upstream by the relay in the neighbour's
  name, with a legacy `GuaranteedDone` whose sender is the neighbour's legacy id; the relay keeps the legacy id
  of the message as the id of the JFP2 message, and consumes the neighbour's Forwarded acknowledgement itself.
  Any other legacy mesh message for such a neighbour (Leave, AddNode) is dropped.

### 8.5 Relay budget

A node relays for at most a configured number of distinct senders at a time, shared by every
protocol it speaks. The budget of a released node is **10**; a hub MAY set another. A datagram from
a sender beyond the budget MUST NOT be relayed.

---

## 9. Message formats

Each class has one layout per schema version. Release 1 defines version 1 of each application
class. Field names are the canonical ones of the application's message model
(`../../architecture.md` §4).

### 9.1 Position (class 0, version 1)

Fixed **103 bytes**. The hot path: no strings, no allocation.

| Field | Type | Bytes |
|---|---|---|
| ObjectId | u32 (`0xFFFFFFFF` = shared cockpit: the recipient's own aircraft) | 4 |
| NetTime | f64, the sender's clock, seconds | 8 |
| Latitude, Longitude, Altitude | f64 × 3 | 24 |
| Pitch, Bank, Heading | f32 × 3 | 12 |
| Velocity XYZ, AngularVelocity XYZ, Acceleration XYZ | f32 × 9 | 36 |
| Rudder, Elevator, Aileron, BrakeLeft, BrakeRight | i16 × 5, fixed point | 10 |
| Elevation | f32 | 4 |
| StaticCgToGround | f32, feet | 4 |
| StateFlags | u8: OnGround 1, ElevationCorrection 2, UserControlled 4, Paused 8 | 1 |

With the fixed header that is 111 bytes per datagram, against about 204 for legacy's equivalent
message, which repeats the full identity on every tick.

### 9.2 Identity (class 1, version 1)

The slowly changing description of an object: model, livery, ICAO type and airline, registration,
flight number and class code. It is sent when it changes and as a **4 s** heartbeat per object and
peer, so that a peer that joined late, or lost a datagram, converges within a bounded window. A
sender MUST send Identity before an object's first Position to a neighbour that agreed the Identity
class, and MUST withhold Position until it can. (A neighbour that agreed Position but not Identity
gets Position alone.)

Layout: ObjectId u32, Flags u8 (IsAircraft 1, IsPlane 2, ClassCodeConfirmed 4), TypeRole u8, then
the strings Callsign, Model, Livery, IcaoType, IcaoAirline, Registration, FlightNumber, ClassCode,
Wtc.

### 9.3 VariableSync (class 2, version 1)

One message for what legacy carries as three (integer, float, string variables). Layout: ObjectId
u32, Count u8, then Count entries of Vuid u32, Kind u8 (0 Int32, 1 Float32, 2 String8) and a
value (i32, f32, or a string of at most 256 bytes). A sender splits an update into messages of at
most **1,000** payload bytes and at most 255 entries. An entry is at most 263 bytes, so a single
entry always fits. The owner of the object is the origin of the datagram; there is no owner field.

### 9.4 Other classes (version 1)

| Class | Layout |
|---|---|
| Event (3) | ObjectId u32, EventId u32, Data u32: 12 bytes |
| FlightPlan (4) | ObjectId u32, then the strings IcaoType, Departure, Destination, Rules, Route, Remarks, Alternate, Speed, Altitude, Callsign, Registration, IcaoAirline, FlightNumber. The owner is the origin. |
| Notes (5) | One comms note: Guid 16, strings Nickname, Callsign, then NoteId u32, Age f32, Channel u16, string Text. A bulk "all notes" reply is one Notes message per note. |
| Weather (6), WeatherReply (9) | String Metar |
| StatusRequest (8) | Flags u8 (HubEnabled 1, HubListRequested 2), Uuid u32: 5 bytes |
| ObjectPosition (18) | ObjectId u32, NetTime f64, Latitude, Longitude, Altitude f64 × 3, Pitch, Bank, Heading, VelocityX, VelocityY, VelocityZ, AngularVelocityX, AngularVelocityY, AngularVelocityZ, AccelerationX, AccelerationY, AccelerationZ, Height f32 × 13, StateFlags u8 (OnGround 1, ElevationCorrection 2, Paused 8): 89 bytes. A position of a non-aircraft object (boat, vehicle); its Identity (§9.2) goes first, as for a Position. The owner is the origin. |
| RemoveObject (19) | ObjectId u32: 4 bytes. The owner is the origin. Guaranteed. |
| PeerInfo (20) | Share u8 (Cockpit 1, FlightControls 2, AncillaryControls 4, NavControls 8: what the sender shares with the recipient), Flags u8 (Hub 1, Atc 2, SimulatorConnected 4), Guid 16, AtcLevel u8, AtcFrequency i16, ActivityCircle u8, strings Nickname, AtcAirport, Version, Simulator |
| CommsRequest (21) | Scope u8 (Session 0, Global 1, All 2): 1 byte. Asks for the recipient notes; the answer is Notes messages (5) or a NotesHistory (22). Guaranteed. |
| Status (7) | Guid 16, string AppVersion, Users u16, AtcCount u16, string AtcAirport, AtcLevel u8, Planes, Helicopters, Boats, Vehicles u16 × 4, HubFlags u8 (HubEnabled 1, GlobalSession 2, PasswordRequired 4), strings Address, Name, About, Voip, NextEvent, Airport, ActivityCircle i32 |

Status always carries every field; no part is conditional.

### 9.5 Variable identification

A variable is identified by a 32-bit `vuid`, the same one legacy uses: a hash of the variable's name,
with `0` remapped to `1` and an alias table for renamed variables. Every node computes it from the
name, so no negotiation is needed.

### 9.6 Not carried by JFP2

Always legacy in release 1: object positions of non-aircraft objects, RemoveObject, ShowOnRadar,
PeerInfo, WeatherRequest, hub directory messages, comms requests and all mesh messages. Edition 2
carries all of these over JFP2 except ShowOnRadar and WeatherRequest, which nothing acts on or sends
and which stay legacy, and the legacy mesh messages that JFP2 replaces by its own (Pulse by the
keepalive, AddNode by MemberAnnounce, Pathfinder by RouteQuery).

### 9.7 Field limits

Every string field has a byte limit (UTF-8 bytes, without the length prefix), so that every message
fits the 1,100-byte payload ceiling (§3.6) by construction. A sender cuts per §4.2.

| Class | Fixed bytes | String limits (bytes) | Largest payload |
|---|---|---|---|
| Position | 103 | — | 103 |
| Identity | 6 + 9 prefixes = 24 | Callsign 32, Model 256, Livery 256, IcaoType 8, IcaoAirline 8, Registration 32, FlightNumber 16, ClassCode 16, Wtc 8 | 656 |
| VariableSync | 5 + per entry 5 (+ 2 + string) | String8 value 256; messages at most 1,000 bytes | 1,000 |
| Event | 12 | — | 12 |
| FlightPlan | 4 + 13 prefixes = 30 | IcaoType 8, Departure 8, Destination 8, Rules 8, Route 512, Remarks 256, Alternate 8, Speed 16, Altitude 16, Callsign 32, Registration 32, IcaoAirline 8, FlightNumber 16 | 958 |
| Notes | 26 + 3 prefixes = 32 | Nickname 32, Callsign 32, Text 768 | 864 |
| Weather, WeatherReply | 2 | Metar 1,024 | 1,026 |
| StatusRequest | 5 | — | 5 |
| ObjectPosition | 89 | — | 89 |
| RemoveObject | 4 | — | 4 |
| CommsRequest | 1 | — | 1 |
| PeerInfo | 22 + 4 prefixes = 30 | Nickname 32, AtcAirport 8, Version 32, Simulator 32 | 134 |
| NotesHistory | 3 | per user 18 + 2 prefixes, Nickname 32, Callsign 32; per note 10 + 1 prefix, Text 768 | 255 × 1,100 = 280,500 (segments, §7.5) |
| AtcStation | 26 + 2 prefixes = 30 | Callsign 12, Name 32 | 74 |
| AtcRelay | 0 + 1 prefix = 2 | Line 1,000 | 1,002 |
| AtcAtis | 2 + 2 prefixes = 6 | Callsign 12, Text 1,000 | 1,018 |
| Status | 34 + 8 prefixes = 50 | AppVersion 32, AtcAirport 8, Address 128, Name 64, About 512, Voip 128, NextEvent 128, Airport 8 | 1,058 |

The largest, Status at 1,058 bytes, makes a 1,086-byte datagram with every header, 1,110 with the
room kept for per-hop protection. Handshakes are about 100 bytes (`Build` is at most 64). A later
schema version of a class MAY raise its limits now that multi-segment delivery exists (§7.5). A text cut to a
limit (a hub's About, a long note) can differ from what legacy peers receive for the same message,
since legacy has no such limits.

### 9.8 NotesHistory (class 22, version 1)

The notes a node holds for several users, as one guaranteed message: the answer to a CommsRequest (§9.4), and for a
late joiner the chat that was written before it came. Scope u8 (the CommsRequest scope), `UserCount` u16, then per user
`Guid` 16, strings `Nickname` and `Callsign` (the limits of Notes, §9.7), `NoteCount` u16, then per note `NoteId` u32,
`Age` f32, `Channel` u16 and the string `Text` (768). A user may have no notes, so that a bulk reply announces every
user. The message is cut at 280,500 bytes, whole notes and then whole users from the end. It is the only class that
needs segments (§7.5); a sender that cannot use them sends the same notes as Notes messages (5), one each, to
the same effect except that a user without notes is not announced. Both reach the application as a bundle of notes.

### 9.9 AtcStation and AtcRelay (classes 23 and 24, version 1)

The two classes of the ATC clients on the mesh (`../../ATC/atc-fsd-plan.md` §4.5): a controller's client (an FSD client such as
EuroScope) is connected to the node it runs next to, and these carry its station and its lines to the other nodes. They are
carried by JFP2 only; legacy has no message for them and a node never sends them over legacy (§2.4). Each is offered and
agreed like any class (§5.3, §5.5): a node sends one only to a neighbour, or through a relay hop, that agreed it, so a build
or a relay without the classes is simply not sent them and nothing else changes for it. This section defines the bodies; the
rules of the application (when a station is sent, how a line is checked and delivered) are the plan's and are not part of the wire.

**AtcStation (23)**: the presence of one controller station on its node. Not guaranteed. The origin of the datagram is the
node the station is on; there is no owner field.

| Field | Type | Notes |
|---|---|---|
| Slot | u8 | 0 the main station, 1 its ATIS: one station per node and slot |
| Flags | u8 | bit 0 Online; clear means the station logged off. The other bits are not assigned and are ignored on reading |
| Facility | u8 | the FSD value: 0 OBS, 1 FSS, 2 DEL, 3 GND, 4 TWR, 5 APP, 6 CTR. Not interpreted by the wire; a reader keeps a value it does not know |
| Rating | u8 | as the station's client sent it |
| Visibility | u16 | nautical miles |
| Frequency | u32 | kHz (128550 is 128.550 MHz); 0 for none |
| Latitude, Longitude | f64 × 2 | degrees |
| Callsign | string | at most 12 bytes: the whole callsign of the station (`EDDM_N_TWR`) |
| Name | string | at most 32 bytes |

The payload is 26 fixed bytes and the two strings. A node sends its stations to every member when one logs in or changes, to a
member that just joined and every 10 s; a station that logs off is sent once with Online clear. A receiver drops a station it has
not heard from for 35 s, and every station of a member that left.

**AtcRelay (24)**: one FSD line that a station's client sent to a station on another node. Guaranteed, unicast. The payload is the
string `Line`: the FSD line without its line ending, at most **1,000** bytes. A longer line is cut by the codec like any text
(§4.2), which would break it, so a sender does not send a line that is longer. The origin of the datagram is the node the
line comes from. A receiver does not take the line on trust: it checks the verb, the characters and that the line's sender is a
station of the origin node before it passes the line to its client.

### 9.10 AtcAtis (class 25, version 1)

The ATIS text of a controller station on its node (`../../ATC/atis-plan.md` §4.3), for the nodes that show it. Like the classes
of §9.9 it is carried by JFP2 only, and it is offered and agreed like any class (§5.3, §5.5): a node or a relay without it is
simply not sent it. Not guaranteed. The origin of the datagram is the node the station is on; there is no owner field.

| Field | Type | Notes |
|---|---|---|
| Slot | u8 | the slot of the station the text belongs to (§9.9): 0 or 1 |
| Letter | u8 | the ATIS letter, ASCII `A` to `Z`; 0 for none. A reader takes any other value as none |
| Callsign | string | at most 12 bytes: the whole callsign of that station (`LSZH_ATIS`) |
| Text | string | at most 1,000 bytes; lines separated by `\n` (0x0A); empty when the station answered with a letter only |

The payload is at most 1,018 bytes, so it is one datagram on every path; there are no segments. A sender cuts a longer text
after the last whole line that fits (the codec's cut at a character boundary, §4.2, is only a backstop). The text is soft state
like the station it belongs to: a node sends it when it changes, to a member that just joined and every 30 s. A receiver keeps
the last one per node and slot and drops it with its station, or when it has not heard it for 65 s. A receiver does not take the
message on trust: it checks the slot, the callsign, the letter and the characters of the text.

---

## 10. Extending the protocol

### 10.1 Compatibility rules

1. **Skip what declares its size; drop what changes the framing.** TLV records, offers of an unknown
   partition, names of an unknown kind and `WireEndPoint` values of an unknown family declare their
   own size, so a reader skips them. An unknown ProtoMajor or flag bit can change where everything
   after it lies, so such a datagram is dropped (§3.7).
2. **Never send what was not agreed.** A sender uses only classes, schema versions, capabilities and
   flags the receiver offered or agreed (§3.3, §3.2, §5.5).
3. **Append, never reuse.** Class numbers, tags, kinds, flag bits, Result values and capability
   bits are assigned once.
4. **Wire shapes never depend on build symbols.** A codec is selected only by the negotiated schema
   version. Simulator or platform build configurations never change a wire layout.
5. **No EOF-sensing.** A reader never decides what a field is by whether bytes remain.
6. **The handshake is permanent** (§5.8).

### 10.2 Registries

Every number space of the protocol. "Unassigned" values MUST NOT be sent, and are handled as the
cited rule says.

| Space | Size | Assigned | Unknown values |
|---|---|---|---|
| Flag bits (§3.2) | 8 bits | 0 Guaranteed, 1 Forwarded, 3 Internal; 2 Coalesced reserved | Drop the datagram |
| Internal classes (§3.3) | u8 | 0 Hello, 1 HelloAck, 2 Join, 3 JoinResult, 4 MemberList, 5 MemberAnnounce, 6 MemberLeave, 7 RouteQuery, 8 RouteAnswer, 9 GuaranteedDone | Not agreed: drop, do not acknowledge |
| Application classes (§3.3) | u8 | 0–25; 255 reserved as Extended | Not agreed: drop, do not acknowledge |
| Offer partitions (§5.3) | u8 | 0 application, 1 internal | Skip the offer |
| Handshake `Result` (§5.2) | u8 | 0, 1, 2 | Read as "no session now" |
| Handshake TLV tags (§5.4) | u16 | 1 Names, 2 Build, 3 ObservedEndPoint, 4 Admission, 5 Candidates | Skip |
| Schema versions of internal classes (§5.5) | u8 | 1 for each, and 2 for MemberList and MemberAnnounce (§5.14) and JoinResult (§5.15) | Not agreed: the lower common version, or none |
| Name kinds (§4.3) | u8 | 0 and 2 assigned (2 since edition 2); 1, 255 reserved | Skip; unresolvable |
| `WireEndPoint` families (§4.4) | u8 | 4 IPv4, 6 IPv6 | Ignore the value |
| Capability bits (§5.6) | 64 | 0 Segments | Not in the AND of both sides, so never agreed |
| ProtoMajor (§3.1) | u8 | 2 | Drop the datagram |

### 10.3 Adding a class or a schema version

At protocol level:
- A **new class** takes the next unused number of its partition and a codec for version 1. It
  becomes visible to a neighbour only when that neighbour offers it.
- A **new schema version** of a class is a new codec. A node offers `[min, new]`; a pair agrees it
  only when both speak it. A codec stays as long as some release may still agree its version.
- A change of header framing is a capability-gated flag, never a change to an existing flag.

How the reference implementation does this, and how to test version skew, is in `implementation.md`
§5.

---

## 11. Security considerations

### 11.1 What release 1 protects

Nothing. JFP2 carries no encryption, signing or replay protection, like legacy. Anyone who knows a
node's name can send a Hello claiming it, as with the legacy header's sender field. The defences
that exist limit the damage of off-path forgery, not of an on-path attacker:
- **Session ids.** To inject into a session an off-path attacker must guess the pair (SenderId,
  RecipientId), 32 bits. A HelloAck is matched on the recipient id alone, 16 bits, which is why an
  observed endpoint or a refusal counts only from the endpoint the Hello went to (§5.4, §5.7).
- **Refusals are guarded** the same way, because a refusal takes a working link off JFP2 for 30 s.
- **Names and sessions** are bound by the handshake, not by source endpoint (§6.1).
- **Unknown nodes get no answer** (§5.7), so a scanner cannot enumerate nodes by sending Hellos. The
  one exception is the cookie challenge of a node in a session (§5.9): it is no larger than the
  Hello, rate-limited, and keeps no state; a non-member session it leads to is limited in number and
  lifetime and carries no application class.

### 11.2 Amplification and resource use

The answer to a Hello goes to its UDP source, so a spoofed Hello that names a known node makes a node
send one HelloAck, about the size of the Hello, to the spoofed address: no amplification, and none
at all for unknown nodes, which get no answer (§5.7). A relay serves a bounded number of senders
(§8.5).

### 11.3 Room left for per-hop protection

Edition 1 builds none of this; the format leaves room. Protection is **per hop**: a relay decodes
to translate between versions and protocols (§8.4), so it must read every payload, and end-to-end
confidentiality does not fit JFP2's relaying. The reserved shape is flag bit 4 `Authenticated`
(sent only toward a neighbour that agreed the capability), an 8-byte per-session send counter after
the forwarded extension, and a 16-byte tag after the payload, over the whole datagram up to the
counter as sent on that hop. §3.6 keeps 24 bytes for it. Handshakes cannot carry the flag (§3.2)
and would be protected through a TLV. The design is in `design-future.md`.

---

## 12. Interoperability

### 12.1 Release 1 as the baseline

26.6 is the oldest JFP2 every later build must work with. A later edition MUST therefore keep every
rule marked as permanent in §5.8 and §10.1, and MUST treat the following as the behaviour of a
release-1 peer:
- it resolves kind-0 names only, drops unresolvable ones, and does not acknowledge them (§4.3);
- it reads a non-zero `Result` as "no session now" (§5.2);
- it ignores a Hello from a node it does not know (§5.7);
- it advertises no capability and offers only the application classes 0–9;
- it drops a datagram with a flag it does not know, and never acknowledges a segment of several
  (§3.2, §7.5);
- it sends a datagram of at most 1,200 bytes and cuts text to the limits of §9.7.

### 12.2 Pairs

| Pair | What happens |
|---|---|
| Edition 2 ↔ edition 2 | Everything of this document, with no legacy datagram between the two nodes, on IPv4 or IPv6. |
| Edition 2 ↔ release 1 or legacy-only, in one session | The edition 2 node joins the session over legacy when the other side takes no JFP2 join (§5.12), or through a hub of edition 2 that speaks both and bridges (§5.13). A node with no IPv4 address is seen by them under its alias (§5.15). Legacy is never handed an IPv6 endpoint. |
| Legacy-only build ↔ any | Legacy only, unchanged. A legacy-only build drops every `0xFA` datagram. |
| Release 1 ↔ a later edition | The later edition names a node by kind 0 while it has a legacy id, so release 1 resolves every name it is sent. New flags go only to a neighbour that agreed their capability, which release 1 never advertises. Non-zero `Result` values mean "no session now" to release 1. A non-member's Hello is ignored by release 1. |
| A relay with one release-1 side and one later side | The forwarded layout is the same for every build, so the relay forwards byte for byte or translates, as today; it never rewrites names. A translating relay keeps the origin's guaranteed id whichever side is release 1. The one exception is a future fan-out (`design-future.md`). |

### 12.3 Coexistence with legacy

- A JFP2 relay between a JFP2 neighbour and a legacy neighbour translates (§8.4); the legacy
  receiver sees an ordinary relayed legacy message.
- Legacy is frozen. New fields, messages and capabilities go into JFP2, never into legacy's codecs.
- Falling back to legacy for a peer is always possible in release 1 (§2.4). In edition 2 it is possible
  for a node that speaks legacy; a JFP2-only node (§5.12) has no legacy to fall back to and a node of an
  earlier release cannot join it.

---

## Appendix A. Example datagrams

These are the exact bytes pinned by the golden tests (`JoinFS.Tests/Jfp2/HandshakeGoldenTests.cs`).
They are a frozen part of this specification.

**A.1 Hello** from 203.0.113.1:6112 (local 20), id `0x1234`, to a peer whose id it does not know yet;
offers Position and Status at [1, 1]; build "26.6.0 JoinFS-FS2024".

```
FA 02 08 34 12 00 00 00                   magic, ProtoMajor 2, Internal, sender 0x1234, recipient 0, class Hello
02 02                                     ProtoMajorMin, ProtoMajorMax
00 00 00 00 00 00 00 00                   Capabilities
34 12                                     SelfAssignedId
00                                        Result
02 00                                     OfferCount
00 00 01 01                               application Position [1, 1]
00 07 01 01                               application Status [1, 1]
01 00 08 00  00 01 71 00 CB E0 17 14      TLV Names: kind 0, legacy id 203.0.113.1, port 6112, local 20
02 00 14 00  32 36 2E 36 2E 30 20 ...     TLV Build: "26.6.0 JoinFS-FS2024" (20 bytes)
```

**A.2 HelloAck** from 198.51.100.2:6112 (local 2), id `0x5678`, offering Position at [1, 1], build
"26.6.0 JoinFS-CONSOLE", answering A.1. A.1's source was 203.0.113.1:6112, so the same HelloAck
ends with the observed endpoint:

```
FA 02 08 78 56 34 12 01                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x1234, class HelloAck
02 02                                     ProtoMajorMin, ProtoMajorMax
00 00 00 00 00 00 00 00                   Capabilities
78 56                                     SelfAssignedId
00                                        Result: accepted
01 00                                     OfferCount
00 00 01 01                               application Position [1, 1]
01 00 08 00  00 02 64 33 C6 E0 17 02      TLV Names: kind 0, legacy id 198.51.100.2, port 6112, local 2
02 00 15 00  32 36 2E 36 2E 30 20 ...     TLV Build: "26.6.0 JoinFS-CONSOLE" (21 bytes)
03 00 07 00  04 CB 00 71 01 E0 17         TLV ObservedEndPoint: family 4, 203.0.113.1, port 6112
```

The three datagrams of the admission exchange of §5.9 (edition 2) are pinned by
`JoinFS.Tests/Jfp2/AdmissionGoldenTests.cs`, which sits next to the golden tests above and never changes
them. The cookie of the examples is `00 01 02 ... 0F`.

**A.3 Hello asking for admission:** A.1 with one more extension at the end, `Admission` empty.

```
FA 02 08 34 12 00 00 00 ... 02 00 14 00 ...  (A.1 up to and including the Build extension)
04 00 00 00                               TLV Admission: empty
```

**A.4 Hello echoing the cookie:** the same, with the cookie.

```
FA 02 08 34 12 00 00 00 ... 02 00 14 00 ...  (A.1 up to and including the Build extension)
04 00 10 00  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F   TLV Admission: the cookie
```

**A.5 The challenge:** from 198.51.100.2:6112 (local 2) to A.3's sender, which came from 203.0.113.1:6112.

```
FA 02 08 00 00 34 12 01                   magic, ProtoMajor 2, Internal, sender 0, recipient 0x1234, class HelloAck
02 02                                     ProtoMajorMin, ProtoMajorMax
00 00 00 00 00 00 00 00                   Capabilities
00 00                                     SelfAssignedId
02                                        Result: not admitted
00 00                                     OfferCount
01 00 08 00  00 02 64 33 C6 E0 17 02      TLV Names: kind 0, legacy id 198.51.100.2, port 6112, local 2
03 00 07 00  04 CB 00 71 01 E0 17         TLV ObservedEndPoint: family 4, 203.0.113.1, port 6112
04 00 10 00  00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F   TLV Admission: the cookie
```

The five datagrams of the join of §5.10 and the members of §5.11 (edition 2), A.6 to A.10, are pinned by `JoinFS.Tests/Net/Jfp2JoinTests.cs`; the two of §5.13, A.11 and A.12, by `JoinFS.Tests/Net/Jfp2MixedSessionTests.cs`.

**A.6 Join** from the node of A.1 (id `0x1234`) to the node of A.2 (id `0x5678`), with no password:

```
FA 02 08 34 12 78 56 02                   magic, ProtoMajor 2, Internal, sender 0x1234, recipient 0x5678, class Join
00                                        Flags: no proof
00 00 00 00 00 00 00 00 ... (32 bytes)    Proof: zeros
```

**A.7 JoinResult** from the node of A.2 to the node of A.1: accepted, session `0x01020304`, one MemberList follows.

```
FA 02 08 78 56 34 12 03                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x1234, class JoinResult
00                                        Result: accepted
04 03 02 01                               Suid
01                                        ListSegments
```

**A.8 MemberList** from the node of A.2, listing one member, 203.0.113.1:6112 (local 20):

```
FA 02 08 78 56 34 12 04                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x1234, class MemberList
00 01                                     Index 0, one entry
01                                        NameCount
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
07  04 CB 00 71 01 E0 17                  EndPointLength 7, WireEndPoint: family 4, 203.0.113.1, port 6112
```

**A.9 MemberAnnounce** from the node of A.2 (id `0x5678`) to a member (id `0x4321`), announcing the member of A.8:

```
FA 02 08 78 56 21 43 05                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x4321, class MemberAnnounce
01                                        NameCount
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
07  04 CB 00 71 01 E0 17                  EndPointLength 7, WireEndPoint: family 4, 203.0.113.1, port 6112
```

**A.10 MemberLeave** from the same node to the same member, for the same member:

```
FA 02 08 78 56 21 43 06                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x4321, class MemberLeave
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
```

**A.11 RouteQuery** from the node of A.1 (id `0x1234`) to the node of A.2 (id `0x5678`), asking for the member of A.8:

```
FA 02 08 34 12 78 56 07                   magic, ProtoMajor 2, Internal, sender 0x1234, recipient 0x5678, class RouteQuery
01                                        Count
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
```

**A.12 RouteAnswer** from the node of A.2 to the node of A.1: it reaches that member directly.

```
FA 02 08 78 56 34 12 08                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x1234, class RouteAnswer
01                                        Count
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
```

**A.13 Hello with Candidates** (edition 2): the Hello of A.1 with its candidates, an IPv6 address and the IPv4 address, appended:

```
05 00 1C 00                               TLV Candidates, 28 bytes
13 06 20 01 0D B8 00 00 00 00 00 00 00 00 00 00 00 01 E0 17    length 19: IPv6 2001:db8::1, port 6112
07 04 CB 00 71 01 E0 17                   length 7: IPv4 203.0.113.1, port 6112
```

**A.14 MemberAnnounce, version 2** (edition 2) from the node of A.2 to the member of A.9, for the member of A.8, with the same two candidates after its endpoint:

```
FA 02 08 78 56 21 43 05                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x4321, class MemberAnnounce
01                                        NameCount
00 01 71 00 CB E0 17 14                   name: kind 0, legacy id 203.0.113.1, port 6112, local 20
07  04 CB 00 71 01 E0 17                  EndPointLength 7, WireEndPoint: family 4, 203.0.113.1, port 6112
02                                        CandidateCount
13  06 20 01 0D B8 00 00 00 00 00 00 00 00 00 00 00 01 E0 17    length 19: IPv6 2001:db8::1, port 6112
07  04 CB 00 71 01 E0 17                  length 7: IPv4 203.0.113.1, port 6112
```

**A.15 JoinResult, version 2** (edition 2) from the node of A.2 to a joiner with no IPv4 address, accepted, session `0x01020304`, one MemberList follows, and the alias `203.0.113.1:6112` local 20 (the node of A.8's address is the admitting node's own):

```
FA 02 08 78 56 34 12 03                   magic, ProtoMajor 2, Internal, sender 0x5678, recipient 0x1234, class JoinResult
00                                        Result: accepted
04 03 02 01                               Suid
01                                        ListSegments
00 01 71 00 CB E0 17 14                   Alias: kind 0, legacy id 203.0.113.1, port 6112, local 20
```

Version 1 of A.7 is unchanged. The bodies of A.15 are pinned by `JoinFS.Tests/Net/Jfp2IPv6OnlyTests.cs`.

**A.16 HubList** (edition 2) from the hub of A.2 on a non-member session, one hub, 203.0.113.10:6112 local 1, with the one IPv4 endpoint it was reached at:

```
FA 02 00 78 56 34 12 0A                   magic, ProtoMajor 2, no flags, sender 0x5678, recipient 0x1234, class HubList
01                                        Count
00 0A 71 00 CB E0 17 01                   Name: kind 0, legacy id 203.0.113.10, port 6112, local 1
E0 17                                     Port 6112
01                                        CandidateCount
07  04 CB 00 71 0A E0 17                  length 7, WireEndPoint: family 4, 203.0.113.10, port 6112
```

**A.17 UserLookupAnswer** (edition 2) from the same hub: user id 7 is a node known by a key name, at an IPv6 endpoint:

```
FA 02 00 78 56 34 12 11                   magic, ProtoMajor 2, no flags, sender 0x5678, recipient 0x1234, class UserLookupAnswer
07 00 00 00                               Uuid 7
02 11 22 33 44 55 66 77                   Name: kind 2 (a key name)
E0 17                                     Port 6112
01                                        CandidateCount
13  06 20 01 0D B8 00 03 00 00 00 00 00 00 00 00 00 03 E0 17    length 19, WireEndPoint: family 6, 2001:db8:3::3, port 6112
```

The bodies of A.16 and A.17 are pinned by `JoinFS.Tests/Jfp2/DirectoryCodecTests.cs`.

**A.18 The whole Hello of edition 2**, pinned by `JoinFS.Tests/Jfp2/Edition2HelloGoldenTests.cs`: a node with a legacy id (203.0.113.1:6112, local 20) and a key name, id `0x1234`, that offers every class of this edition, advertises Segments, and lists an IPv6 and an IPv4 candidate. The offers are in the order of the reference implementation; a reader does not depend on it.

```
FA 02 08 34 12 00 00 00                   magic, ProtoMajor 2, Internal, sender 0x1234, recipient 0, class Hello
02 02                                     ProtoMajorMin, ProtoMajorMax
01 00 00 00 00 00 00 00                   Capabilities: bit 0 Segments
34 12                                     SelfAssignedId
00                                        Result
1E 00                                     OfferCount: 30
00 07 01 01  00 08 01 01  00 01 01 01  00 02 01 01  00 00 01 01    application Status, StatusRequest, Identity, VariableSync, Position, each [1, 1]
00 03 01 01  00 04 01 01  00 05 01 01  00 06 01 01  00 09 01 01    Event, FlightPlan, Notes, Weather, WeatherReply
00 0A 01 01  00 0B 01 01  00 0C 01 01  00 0D 01 01                HubList, UserListRequest, HubUser, UserPositionsRequest
00 0E 01 01  00 0F 01 01  00 10 01 01  00 11 01 01                UserPositions, Online, UserLookup, UserLookupAnswer
00 12 01 01  00 13 01 01  00 14 01 01  00 15 01 01  00 16 01 01    ObjectPosition, RemoveObject, PeerInfo, CommsRequest, NotesHistory
01 02 01 01  01 03 01 02  01 04 01 02                              internal Join [1, 1], JoinResult [1, 2], MemberList [1, 2]
01 05 01 02  01 06 01 01  01 07 01 01  01 08 01 01                  MemberAnnounce [1, 2], MemberLeave, RouteQuery, RouteAnswer
01 00 10 00  00 01 71 00 CB E0 17 14  02 11 22 33 44 55 66 77       TLV Names: the legacy id, then the key name
02 00 14 00  32 36 2E 36 2E 30 20 ...                               TLV Build: "26.6.0 JoinFS-FS2024"
05 00 1C 00  13 06 20 01 0D B8 ... 01 E0 17  07 04 CB 00 71 01 E0 17   TLV Candidates: IPv6 2001:db8::1 and IPv4 203.0.113.1, port 6112
```

A node of 26.6 reading this Hello skips every offer, tag and capability bit it does not know (§5.3, §5.4, §5.6) and agrees the ten application classes it has.

**A.19 The Hello with the ATC classes**, pinned by `JoinFS.Tests/Jfp2/AtcHelloGoldenTests.cs`: the Hello of A.18 with the offers of AtcStation (23) and AtcRelay (24) appended after NotesHistory and the offer count raised. A.18 stays as it is, as the build before it sent it; nothing else of the Hello differs.

```
20 00                                     OfferCount: 32
...                                       the offers of A.18 up to NotesHistory, unchanged
00 17 01 01  00 18 01 01                  AtcStation, AtcRelay, each [1, 1]
...                                       the internal offers, the tags and the rest as in A.18
```

The body of an AtcStation is pinned by `JoinFS.Tests/Jfp2/AtcCodecTests.cs`: for the station slot 1, online, facility 4, rating 9, visibility 258, 118.380 MHz, latitude 1.5, longitude -2.0, callsign `EDDM_TWR`, name `Al`:

```
01 01 04 09 02 01 6C CE 01 00 00 00 00 00 00 00 F8 3F 00 00 00 00 00 00 00 C0 08 00 45 44 44 4D 5F 54 57 52 02 00 41 6C
```

**A.20 The Hello with the ATIS class**, pinned by `JoinFS.Tests/Jfp2/AtcAtisHelloGoldenTests.cs`: the Hello of A.19 with the offer of AtcAtis (25) appended after AtcRelay and the offer count raised. A.19 stays as it is, as the build before it sent it; nothing else of the Hello differs.

```
21 00                                     OfferCount: 33
...                                       the offers of A.19 up to AtcRelay, unchanged
00 19 01 01                               AtcAtis, [1, 1]
...                                       the internal offers, the tags and the rest as in A.18
```

The body of an AtcAtis is pinned by `JoinFS.Tests/Jfp2/AtcCodecTests.cs`: for slot 1, letter `B`, callsign `LSZH_ATIS`, text `RWY 14` and `QNH 1013` on two lines:

```
01 42 09 00 4C 53 5A 48 5F 41 54 49 53 0F 00 52 57 59 20 31 34 0A 51 4E 48 20 31 30 31 33
```

---

## Appendix B. Constants

| Name | Value | Section |
|---|---|---|
| Magic | `0xFA` | 3.1 |
| ProtoMajor | 2 | 3.1 |
| Datagram ceiling | 1,200 bytes | 3.6 |
| Payload ceiling | 1,100 bytes | 3.6 |
| Hello retry | 2 s, 5 attempts, then 30 s cooldown | 5.7 |
| Admission: Hellos of a stranger | 3 in all, every 2 s | 5.9 |
| Admission: cookie secret | rotated every 60 s, the previous one accepted | 5.9 |
| Admission: challenges answered | 10 per second, burst 20 | 5.9 |
| Non-member sessions | 256 at once, 60 s each | 5.9 |
| Directory request: silence before legacy / IPv6 request given up / memory of a legacy-only address | 2 s / 7 s / 1 hour | 5.16 |
| HubList entries per message / endpoints kept for a hub / candidates a reader keeps | 8 (1,000 bytes) / 5 / 8 | 5.16 |
| UserPositions users per message | 34 (30 sent by a hub) | 5.16 |
| Join: repeat / give up | 2 s, 5 attempts / 15 s | 5.10 |
| Join over JFP2 before legacy: silence / memory of a legacy-only address | 2 s / 1 hour | 5.12 |
| MemberList entries per datagram | 1,000 bytes | 5.10 |
| Expiry of a member linked over JFP2 | 30 s, renewed by each Hello or HelloAck | 5.10 |
| RouteQuery interval / member not asked again after a confirmation / route given up | 5 s / 10 s / 15 s | 5.13 |
| Keepalive Hello | 5 s | 6.2 |
| Session expiry without an answer | 15 s | 6.2 |
| Guaranteed retransmit / give up | 2 s / 180 s | 7.1 |
| Segments of a message / payload per segment / messages in pieces at a receiver | 255 / 1,100 bytes / 8 | 7.5 |
| Duplicate window | 30 s | 7.2 |
| Identity heartbeat | 4 s | 9.2 |
| VariableSync message size | 1,000 bytes, 255 entries | 9.3 |
| Relay budget | 10 senders (released nodes) | 8.5 |
| IPv6 head start over IPv4 | 250 ms | 5.14 |
| Link on IPv4 tries IPv6 / IPv6 held off after silence | 60 s / 60 s | 5.14 |
| Candidates a reader keeps | 8 | 5.14 |

---

## Appendix C. Change history

| Edition | Date | Change |
|---|---|---|
| 1 | 2026-10 | The wire of JoinFS 26.6: 8-byte names, per-origin guaranteed ids, field limits and the 1,200-byte ceiling, the observed endpoint, and defined handling of unknown values. The development history before this edition is `history/`. |
| 2 | 2026-10 | Stand-alone JFP2 and IPv6 (`standalone-ipv6-plan.md`, stages 1 to 12). Name kind 2 (§4.3); Hello extension tags 4 `Admission` and 5 `Candidates` (§5.4); `Result` 2 (§5.2); capability bit 0 `Segments` (§5.6); internal classes 2 to 8 (Join, JoinResult, MemberList, MemberAnnounce, MemberLeave, RouteQuery, RouteAnswer); application classes 10 to 22 (the directory, ObjectPosition, RemoveObject, PeerInfo, CommsRequest, NotesHistory); schema version 2 of MemberList, MemberAnnounce and JoinResult; the sections §5.9 to §5.16, §7.5 and §9.8; examples A.3 to A.17. The envelope, the Hello fixed fields and offer layout, the flags and every class and tag of edition 1 are unchanged: the goldens of 26.6 (A.1, A.2) are untouched, and the Hello of this edition is pinned beside them (A.3, A.4, A.13). |
| 2 | 2026-11 | Application classes 23 `AtcStation` and 24 `AtcRelay`, for the ATC clients on the mesh (`../../ATC/atc-fsd-plan.md`, stage 6): §3.3, §9.7, §9.9, §10.2 and the Hello of A.19. Appended after class 22, so no class, tag or number changes; the Hello of A.18 is kept as the one of the build before. A node without the classes does not agree them and is not sent them. |
| 2 | 2026-12 | Application class 25 `AtcAtis`, a controller's ATIS text (`../../ATC/atis-plan.md`, stage 2): §3.3, §9.7, §9.10, §10.2 and the Hello of A.20. Appended after class 24, so no class, tag or number changes; the Hello of A.19 is kept as the one of the build before. A node without the class does not agree it and is not sent it. |

---

## References

- `../network-protocol.md`: the legacy wire protocol.
- `../../architecture.md`: how the application uses the protocol.
- `goals.md`, `rationale.md`, `implementation.md`, `roadmap.md`: the other JFP2 documents.
- RFC 2119 and RFC 8174: requirements language.
