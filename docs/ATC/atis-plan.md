# ATIS for pilots and TeamSpeak: design and plan

**Status:** decisions taken with the owner on 2026-12-16 (§3); where the stages stand is in §6. Branch: `atc-improvements`.

A controller's ATIS (`LSZH_ATIS`, the second EuroScope connection of `atc-fsd-plan.md` stage 10) reaches every node of the
session with its letter and text. A pilot reads it in the chat with `.atis LSZH`. The hub's webhook gives the list of ATIS
stations to the TeamSpeak tool, which opens a channel for each ATIS frequency with the text in its description.

How to read this: §1 the people, §2 what they need, §3 the decisions and the alternatives that were turned down, §4 the design
(§4.6 is the webhook format, written to be handed to the TeamSpeak tool's developers as it is), §5 the stages, §6 status and
session rules, §7 risks and open questions, §8 the prompt and the model for each stage's session. It builds on `atc-fsd-plan.md` (the gateway, `AtcSession`, the ATIS connection of
§4.2, the relay rules of §4.3 and §4.4) and `FSD-protocol.md` (the `ATIS` query, `NEWATIS`, `NEWINFO`).

---

## 1. The people in the stories

| Name | Who |
|---|---|
| **Ben** | Controller. EuroScope with `LSZH_TWR` and its ATIS `LSZH_ATIS` on 128.525, connected to the JoinFS on the same PC. |
| **Pia** | Pilot on the current build. |
| **Hank** | Runs the console hub of the session, started with `--comswebhookuri` pointing at the TeamSpeak tool. |
| **The TeamSpeak tool** | The receiver behind the webhook, maintained by other developers. Today it moves pilots to the channel of their COM frequency. |

## 2. What they need

| # | Story | Served by |
|---|---|---|
| 1 | Pia types `.atis LSZH` (or `.atis lszh_atis`) and reads the frequency, letter and text of Ben's ATIS. | Pia's JoinFS, from what it already holds: nothing is asked of the network at that moment |
| 2 | Pia types `.atis` and sees which ATIS stations the session has. | the same |
| 3 | Pia tunes 128.525 and finds a TeamSpeak channel for it whose description is the ATIS text, even when nobody else is in it. | Hank's webhook and the TeamSpeak tool |
| 4 | Ben changes the letter or the text; Pia and the channel have the new one within about a minute. | Ben's gateway and the mesh |
| 5 | Ben disconnects the ATIS; it leaves `.atis` and the webhook list, and the tool can close its channel. | the station's logoff (`atc-fsd-plan.md` §4.5, unchanged) |

## 3. Decisions

Decided with the owner on 2026-12-16. Do not re-open them in an implementation session; a stage that cannot be built as
decided stops and reports (§6).

| # | Decision | Turned down, and why |
|---|---|---|
| D1 | **The controller's node publishes its ATIS text** on the mesh, in a new JFP2 class `AtcAtis` (25). Every node keeps the ATIS texts of the session; `.atis` and the webhook read them. | *Asking at `.atis` time* (a request to the ATIS node, which asks EuroScope and answers): asynchronous, needs a timeout in the chat, needs `atc-fsd-plan.md` §4.4 loosened or two new classes anyway, and the webhook would have to poll every ATIS to see a change. *The text in a version 2 of `AtcStation`:* up to 1 KB repeated every 10 s for every station. *`AtcRelay` group lines:* they reach only nodes with a station, §4.4 drops them at a pilot and at the hub, and a late joiner never gets them. |
| D2 | **The webhook uses the URI and method it has** (`--comswebhookuri`, `--comswebhookmethod`) **and its key `comsupdate`, with ATIS bodies that carry the complete list of ATIS stations** every time, plus the stations gone since the last body as `"online": false` (§4.6; the key `atisupdate` until 2026-12-17). | *A second option for an ATIS URI:* one endpoint is simpler to set up. *One event per change:* a missed request or a hub restart would leave the tool's channels wrong until the next change; a complete list lets it reconcile. |
| D3 | **JoinFS defines the JSON; the TeamSpeak tool's developers implement it.** §4.6 is the contract. | — |
| D4 | **ATIS stations only**: a station whose callsign ends in `_ATIS` (`AtcGateway.IsAtisCallsign`), in either slot. An ATIS that logs in without a main station is slot 0 (`atc-fsd-plan.md` stage 10, deviation 1). | *Also the controller info of a main station* (VATSIM's `.atis LSZH_TWR`): Q1. The message carries the slot, so it can come later without a new class. |
| D5 | **Shorthand.** An argument without `_` is an airport: `.atis LSZH` shows `LSZH_ATIS` and every `LSZH_*_ATIS` (a departure and an arrival ATIS). Case does not matter. `.atis` alone lists the ATIS stations of the session. | — |
| D6 | **The text is the ATIS client's own answer** to an `ATIS` query that the gateway sends it: `$CR` lines of type A, T and E, or the same as `#TM` lines (`FSD-protocol.md`). JoinFS never makes up or edits ATIS text; it removes control characters and cuts at whole lines. | *Text typed into JoinFS:* a second place to keep an ATIS. *Reading `NEWATIS`:* a letter and a few words, not the text. |
| D7 | **`AtcAtis` is soft state, like `AtcStation`**: not guaranteed; sent when the text changes, to a member that just joined, and every 30 s. The receiver keeps the last one and drops it with its station. | *Guaranteed, on change only:* a retry that arrives after a newer text leaves the old one in place until the next change, perhaps an hour. Preventing that needs a revision number that survives a restart (a node keeps its id across restarts). Repeating heals it within 30 s, for about 1 KB per 30 s. |
| D8 | **At most 1,000 bytes of text** (UTF-8, the limit of `AtcRelay`'s line), cut at whole lines, so a message is one datagram; no segments. | *Segments* (`protocol.md` §7.5): only NotesHistory uses them. Ask again if a real ATIS does not fit (R6). |

**Out of scope:** the controller info of main stations (Q1); the ATIS on the hub's WebSocket feed (Q2); the existing problems
of `comsupdate` (Q3); anything the TeamSpeak tool does with the list.

## 4. Design

### 4.1 Parts

```
 EuroScope ATIS ◀─$CQ ATIS─ AtcGateway ─SetLocalAtis─▶ AtcSession ─AtcAtis (25)─▶ AtcSession of every node
 connection     ─$CR / #TM▶  (capture)                                                 │  Atis (list)
                                                                   ┌───────────────────┴───────────────────┐
                                                        .atis (LiveChatSource)          WebhookService + AtisWebhookFeed
                                                                                        (CONSOLE)
```

| Part | Where | Stage |
|---|---|---|
| `FsdAtisReply`: one line of an answer to an `ATIS` query, either form | `JoinFS.Fsd/` | 1 |
| The capture: asking the local ATIS, collecting the answer | `AtcGateway` (`JoinFS/Atc/`) | 1 |
| The `AtcAtis` message and its codec | `JoinFS.Messages/` | 2 |
| The ATIS table: sending, receiving, checking, dropping, `Atis` | `AtcSession` (`JoinFS/Session/`) | 3 |
| `AtisQuery` (the argument and the matching) and the `.atis` command | `JoinFS/Atc/AtisQuery.cs`, `JoinFS/Live/LiveChatSource.cs` | 4 |
| `AtisWebhookFeed` (when to send, the JSON) and the sending | `JoinFS/AtisWebhookFeed.cs` (no `#if`, so the tests see it), `JoinFS/WebhookService.cs` | 5 |

Rules from the thread model (`docs/architecture.md` §2): the capture, the table and the webhook's decisions run on the app thread
under `conch`. The chat reads `AtcSession.Atis` from the UI thread under `conch`, as it reads the notes. The webhook's HTTP
request runs off the thread, as today. No new thread, no new lock.

### 4.2 The capture on the controller's node (stage 1)

**`FsdAtisReply`** (in `JoinFS.Fsd`) reads one line of an answer in either form:
- `$CR<atis>:<to>:ATIS:<type>:<value>`. The value is every field after the type, joined with `:` again: an ATIS text may
  contain colons, which `FsdLine` splits into fields.
- `#TM<atis>:<to>:ATIS <type> <value>`.

Types: `A` the letter, `T` one line of text, `E` the end (with the number of lines sent, itself included). `Z` and `V` are
read and ignored. The order is not fixed: EuroScope sends `V`, the `T` lines, `Z`, `A`, then `E` (stage 0), so the letter
arrives after the text.

**`AtcGateway`:**
- The local ATIS is the station of this instance whose callsign ends in `_ATIS`: slot 1, or slot 0 for an ATIS logged in alone.
- It asks `$CQSERVER:<atis>:ATIS`:
  - when the ATIS sends its first `%`;
  - after relaying a `NEWATIS` or `NEWINFO` the ATIS sent (`$CQ<atis>:@94835:NEWATIS:...`; these already pass through `Route`);
  - every 60 s (`AtisPollIntervalMs`) while the ATIS is online, for a text changed without a new letter.

  One question at a time: a trigger while a question is open is dropped.
- The answer comes as lines to `SERVER`. Today `OnLine`'s `SERVER` branch answers only `$PI` and `$CQ` and ignores everything
  else; the ATIS client's `$CR` and `#TM` lines of type `ATIS` are collected there instead: the letter, and the lines in order.
  The answer is complete at `E`, or 5 s after the question if at least one line came.
- **The fallback.** No line within 5 s, and a main station is logged in: the gateway asks once more as the main station
  (`$CQ<main>:<atis>:ATIS`) and from then on uses whichever form answered. While that question is open, the ATIS client's answer
  lines to the main's callsign go to the gateway and not to the main connection (`atc-fsd-plan.md` §4.3, the row "the other
  connection of this instance"); outside a question they are delivered as today, so the controller can still ask for their own
  ATIS from EuroScope. If neither form answers, the event log says once "`<atis>` does not answer ATIS queries", and the gateway
  keeps asking every 60 s.
- The result is `AtcAtisText(string Callsign, string Letter, string Text)`: the letter `A` to `Z` or empty; the lines joined
  with `\n`, control characters removed, cut after the last whole line that fits in 1,000 UTF-8 bytes (the event log says so
  once per station, R6). It is a record, so equality tells a change.
- Details (stage 1): any answer line, `Z` or `V` included, counts as an answer, so no fallback follows it. The lines of one
  answer go to one recipient: an answer to `SERVER` that comes late, during the question as the main station, is not mixed
  with the other. A line with a control character is no FSD line; it is cleaned of them and read only as an answer. With two
  `_ATIS` stations on one instance only the one of slot 1 is asked.
- On a change: `IAtcMesh.SetLocalAtis(slot, text)`, and the event log says "ATIS `LSZH_ATIS`: information B, 5 lines". An
  answer with no letter and no line is no answer.

**The fake client** (`JoinFS/util/fake_fsd_client.py`) gets three options: `--atis-letter B --atis-text "LINE ONE|LINE TWO"`
answers an `ATIS` query to its callsign with `$CR` lines A, T..., E; `--atis-tm` answers in the `#TM` form instead;
`--atis-ignore-server` does not answer a query from `SERVER`, to exercise the fallback.

### 4.3 The class `AtcAtis` (stage 2)

Class 25, appended after `AtcRelay` the way `protocol.md` A.19 appended 23 and 24 after NotesHistory; version 1; not
guaranteed; JFP2 only (`LegacyPlugin.CanCarry` says no, as for 23 and 24). The canonical message goes in
`JoinFS.Messages/Messages/AtcMessages.cs`, the codec `AtcAtisV1Codec` in `JoinFS.Messages/Codecs/AtcCodecs.cs`.

| Field | Type | Notes |
|---|---|---|
| Slot | u8 | the slot of the station it belongs to: 0 or 1 |
| Letter | u8 | ASCII `A` to `Z`; 0 none. A reader takes any other value as none |
| Callsign | string | at most 12 bytes: the station's callsign |
| Text | string | at most 1,000 bytes; lines separated by `\n` (0x0A); empty when the station answered with a letter only |

The payload is at most 2 + 2 prefixes (of 2 bytes) + 12 + 1,000 = 1,018 bytes, inside the 1,200-byte datagram with every header.

What `docs/network/jfp2/implementation.md` §5 asks of a new class, all in this stage:
- `MessageClasses.AtcAtis = 25`, the `MessageKind`, `IMessageHandler`, the descriptor appended to `Jfp2Profile.Default`, the
  limit constants next to the fields;
- `protocol.md`: §3.3, §9.7, a new §9.10, Appendix A.20 (the Hello with 33 offers) and a row in Appendix C;
- a new `AtcAtisHelloGoldenTests` pins A.20. A.18 and A.19 and their tests stay as they are: `AtcHelloGoldenTests` builds its
  Hello from `Jfp2Profile.Default.Without(MessageClasses.AtcAtis)`, as stage 6 of atc-fsd did for A.18. No golden is regenerated;
- the body golden in `AtcCodecTests`, the limits test, a case in `EveryJfp2DatagramSent_IsAtMost1200Bytes`, a skew case in
  `Jfp2VersionSkewTests` (a build without class 25 is not sent it); `Jfp2WireCharacterizationTests` and `ProfileTests` updated
  on purpose;
- `implementation.md` §4 (33 offers) and the dissector (`JoinFS/util/wireshark/joinfs.lua`).

`Network.Handle(AtcAtis)` exists and does nothing until stage 3. Nothing sends the class in this stage.

### 4.4 The ATIS table (stage 3)

`AtcSession`, through `IAtcMesh` where the gateway needs it:
- **`SetLocalAtis(int slot, AtcAtisText text)`** (the interface method and a plain store come in stage 1; sending in this
  stage). A changed text is broadcast as `AtcAtis`. A text whose station is not announced yet goes right after the station's
  first `AtcStation`. It is cleared, without a message, when the station of its slot logs off or is lost to the crossing-login
  rule (`atc-fsd-plan.md` §4.6): the station's logoff says enough.
- **Repeats.** To a member that just joined (`OnPeerEstablished`): the texts right after the stations. Every 30 s (`AtisRepeatS`):
  the local texts.
- **`Handle(AtcAtis)`** drops the message unless the sender is a member and not this node, the slot is below `Slots`, and the
  callsign is a valid station callsign ending in `_ATIS` (D4). The text is cleaned again (control characters other than `\n`
  removed, cut to 1,000 bytes) and the letter checked (`A` to `Z`, else none). It is kept per (node, slot) with the time it was
  heard.
- **Dropped** with the station of the same (node, slot) (logoff, expiry, member left), and when not heard for 65 s (twice the
  repeat, plus 5 s).
- **`Atis`**: the ATIS stations of the session, an immutable list sorted by callsign, of `AtcAtisEntry(string Callsign, int
  FrequencyKhz, string Letter, string Text)`. It holds every station with an `_ATIS` callsign of the published table plus this
  node's own, with its frequency, and with the letter and text of a held text of the same node, slot **and callsign**. A text
  that arrived before its station, or that is for an older callsign, is not shown. Letter and text are both empty when no text
  is held. The list is rebuilt when anything in it changes, and `AtisVersion` counts the rebuilds, so the webhook sees a change
  without comparing lists.
- The event log gets one line when an ATIS of another node comes, goes or gets a new letter. That line is this stage's check.
- Details (stage 3): the log compares the list with what it last said, from `DoWork`, and after a line not again for 5 s
  (`AtisLogIntervalS`), so a peer that changes its letter on every tick cannot fill the log.
  A station and its text of one tick make one line. A text is stored whether or not its station is known. The capture and
  the table clean and cut a text with one class, `AtisLines` (`JoinFS/Atc/`).

### 4.5 `.atis` in the chat (stage 4)

**`AtisQuery`** (`JoinFS/Atc/AtisQuery.cs`, plain code with tests) takes the argument and `AtcSession.Atis` and returns the
entries that match:
- no argument: all of them;
- otherwise the argument is trimmed and upper-cased; without `_` it is an airport and matches `<ICAO>_ATIS` and `<ICAO>_*_ATIS`
  (D5); with `_` it matches that callsign only.

**`LiveChatSource.Command`** (UI thread) reads `main.network.Atc.Atis` under `conch`, runs the query and adds local lines,
kept for an hour like those of `.help`:

| Case | Lines |
|---|---|
| `.atis`, none in the session | `No ATIS in the session.` |
| `.atis`, some | `ATIS in the session:`, then one line per station: `LSZH_ATIS 128.525 information B` |
| a match with text | `LSZH_ATIS 128.525 information B`, then each line of the text |
| a match without text | `LSZH_ATIS 128.525: no ATIS text received` (its controller runs an older build, or its client did not answer) |
| no match | `No ATIS LSZH_ATIS in the session.`, or for an airport `No ATIS for LSZH in the session.` |

Without a letter the header has no "information B"; without a frequency it has no frequency. `.help` gets the line
`.atis [airport or callsign] - Show an ATIS of the session`. The new strings go into `JoinFS.UI/Resources/Strings.resx` and its
eight translations.
- Details (stage 4): what of a text is shown is `AtisQuery.Lines`, since a peer's text can hold up to about 1,000 lines and
  Unicode format characters: format characters (U+202E reverses the direction) and line and paragraph separators are removed,
  blank lines are left out, and at most 30 lines of one station are shown, then `12 more lines not shown`. A text with no
  line left is shown as none received. The table keeps the text as it is.

### 4.6 The webhook format (stage 5): the contract for the TeamSpeak tool

*This section is written to be handed to the TeamSpeak tool's developers as it is.*

JoinFS in its console build, started with `--comswebhookuri <uri>` (and optionally `--comswebhookmethod`, default `PUT`),
sends two kinds of body to that URI, with that method, as `application/json`. Both have the key `comsupdate`:
- the pilots whose COM1 or COM2 frequency changed (unchanged: `callsign`, `nickname`, `com1`, `com2`);
- **the session's ATIS stations** (new): every ATIS station of the session at this moment with `"online": true`, and each
  station gone since the previous ATIS body, once, with `"online": false`.

```json
{
  "comsupdate": [
    { "callsign": "EDDS_ATIS", "com1": "123.130", "text": "STUTTGART INFORMATION B ...", "online": true },
    { "callsign": "EDDS_D_ATIS", "com1": "126.130", "text": "STUTTGART DEPARTURE INFORMATION K ...", "online": false }
  ]
}
```

A body holds pilots or ATIS stations, never both. An entry with `online` is an ATIS station.

| Field | Meaning |
|---|---|
| `callsign` | The ATIS station; ends in `_ATIS`; appears once in a body. An airport can have several (`EDDF_A_ATIS`, `EDDF_D_ATIS`). |
| `com1` | The ATIS frequency, MHz with three decimals, written exactly as `com1` and `com2` of the pilots, so pilots tuned to it are moved to the same channel. |
| `text` | The ATIS text, lines separated by `\n`, at most 1,000 bytes; the information letter is in it. `""` when the station sent none (its controller runs an older JoinFS, or the ATIS client did not answer). |
| `online` | `true`: the station is on this frequency now. `false`: the station has gone (its controller logged off or left the session, or it has not been heard for 65 s); `com1` and `text` are as last sent. |

**When it is sent:**
- when the stations change: an ATIS comes or goes, or its frequency or text changes;
- again every 5 minutes, with the stations online then (no `false` entries);
- as an empty list, `{"comsupdate": []}`, at the 5-minute repeat while there is no ATIS.

Only stations with a frequency are listed; a station whose frequency goes is sent as `false`. A station whose frequency
changes is sent once, `true`, with the new frequency. Requests are sent one at a time; stations that change while a request is
under way are sent when it ends, so bodies arrive in order.

**What the tool can do with it:** open or keep a channel for each `true` frequency and set its description to `text`; close or
clear the channel of a `false` station. A `false` entry is sent once: a request that fails, or a hub that restarts, loses it.
To recover, a tool can also treat every ATIS station it knows that is missing from an ATIS body as gone: each ATIS body lists all
the stations online (an empty body is always an ATIS body, since a pilots' body is never empty), and the 5-minute repeat makes
good any body missed. A receiver that only wants the pilots must skip the entries with `online`. With the method `GET` no body is
sent at all, so the ATIS stations cannot be carried: use `PUT`, `POST` or `PATCH`.

**Implementation** (not part of the contract):
- `AtisWebhookFeed` (`JoinFS/AtisWebhookFeed.cs`, no `#if`) has `Tick(nowSeconds, atis, atisVersion)`, which returns the JSON to
  send, or null. It returns a body when `AtisVersion` moved and the JSON differs from the last one sent, and every 300 s.
  "Last sent" starts as the empty list, so a hub that has just started and knows no ATIS sends nothing before its first repeat.
- The frequency goes through one formatter shared with `comsupdate`: `WebhookService.FormatFreq` moves out of the `#if` with its
  output unchanged.
- `WebhookService` calls the feed every `DoWork` and keeps at most one ATIS request under way, holding only the latest pending
  body.
- With `GET`, one line in the log at start says that the ATIS list is not sent.
- The help text of `--comswebhookuri` and `JoinFS/libs/CONSOLE/Old-Readme.txt` describe both bodies.
- After stage 5 (2026-12-17, the owner's request for the TeamSpeak tool): the body moved from the key `atisupdate` (fields
  `callsign`, `frequency`, `letter`, `text`, the complete list only) to `comsupdate` entries with `com1` and `online`; `letter`
  went (the text carries it). The feed keeps the stations of its last body and sends those no longer listed as `false`.
- Details (stage 5): the 300 s are counted from the last body, whether it was a change or a repeat. The one-at-a-time rule is
  `LatestBodySender`, beside the feed, so that the tests see it. `comsupdate` is sent as before, each request on its own. A failed
  request is not tried again: the next change or repeat makes it good. A request that hangs holds the next back for at most
  `HttpClient`'s 100 s.

## 5. Stages

Stage 0 is the owner's check with today's build; stages 1 to 5 are one session each.

---

### Stage 0. What EuroScope answers (owner, no code)

**Purpose.** Before stage 1: find out whether EuroScope's ATIS connection answers an `ATIS` query, in which form, and what
frequency its `%` carries (stage 10's open question 4). The fake client on a second node asks Ben's ATIS through today's relay
(atc-fsd stages 8 and 10) and prints what comes back.

1. JoinFS A with the ATC listener on; EuroScope connected with the main station and the ATIS (`LSZH_ATIS`), as in stage 10's check.
2. JoinFS B in the same session (both on the hub, or B joined to A): another PC, or a second instance on the same PC started
   with `-fsd 6810`.
3. On B's PC: `python JoinFS/util/fake_fsd_client.py --port 6810 --callsign TEST_TWR --freq 118.100`
4. Wait until the fake client prints `<< #AALSZH_ATIS:...` and `<< %LSZH_ATIS:...`. Note the `%` line: the facility and the
   frequency field.
5. Type `$CQTEST_TWR:LSZH_ATIS:ATIS` and copy every `<<` line of the next 10 s into the stage's row in §6.

| What comes back | What it means |
|---|---|
| `$CRLSZH_ATIS:TEST_TWR:ATIS:A:B`, lines `...:ATIS:T:...`, `...:ATIS:E:5` | The `$CR` form. Go on with stage 1. |
| `#TMLSZH_ATIS:TEST_TWR:ATIS ...` lines | The `#TM` form. Go on with stage 1. |
| No `#AALSZH_ATIS` at step 4, or an `$ER` "No such callsign" at step 5 | The ATIS never sent a `%`, so it was never announced. Stop and report: stage 10 is affected too. |
| Nothing | Look for "ATC line dropped" in both monitors. If there is none, EuroScope does not answer: stop and report. |

The ATIS connection was never told of `TEST_TWR` (only the main connection learns the other stations), so an answer also shows
that EuroScope answers a callsign it does not know. Whether it answers `SERVER` only stage 1's check can tell; stage 1 has the
fallback. Write the EuroScope findings into `euroscope-setup.md` §5 as well (stage 10's check).

---

### Stage 1. Capture

**Story.** *As Ben, I connect my ATIS; my JoinFS logs its letter and the number of lines, and logs again when I change it.*

**Build** (§4.2): `FsdAtisReply`; the capture in `AtcGateway` with its triggers and the fallback; `IAtcMesh.SetLocalAtis` and a
plain store in `AtcSession` (no sending yet); the fake client's three options.

**Tests:** both forms; colons inside a text line; the end at `E` and after 5 s; one question at a time; each trigger (first `%`,
`NEWATIS`, `NEWINFO`, 60 s); the fallback and its answer kept from the main connection; an answer outside a question delivered
as before; the cut at whole lines; control characters; an ATIS in slot 0; no `SetLocalAtis` when the text is the same.

**Check.** Ben's EuroScope ATIS: the event log shows the letter and the line count within 5 s of its first `%`; a new letter in
EuroScope logs the new one within 60 s. If the log says "does not answer", copy the monitor into §6 and stop.

---

### Stage 2. Wire

**Story.** *As the maintainer, the class `AtcAtis` exists, is specified and pinned; nothing sends it yet.*

**Build** (§4.3), with the documents it lists.

**Tests:** as §4.3 lists them; A.18 and A.19 unchanged.

**Check.** None beyond the tests and the six configurations building; nothing sends the class.

---

### Stage 3. The ATIS table

**Story.** *As Pia, my JoinFS holds the text of Ben's ATIS from the moment it is on, and forgets it when Ben disconnects.*

**Build** (§4.4): sending, repeating, receiving, the checks, dropping, `Atis` and `AtisVersion`, the event log line;
`Network.Handle(AtcAtis)` calls the session part.

**Tests:** in `AtcSessionTests` style with `SessionRig`, and a `TestMesh` scenario like `AtcStationMeshTests`: sent on change and
every 30 s; a late joiner gets it at once; dropped at the logoff, on expiry and when the member leaves; a text before its station
is shown once the station comes; a text whose callsign the node did not announce is not shown; a callsign without `_ATIS`
dropped; a build without class 25 gets nothing and nothing else changes for it.

**Check.** Ben's ATIS on, Pia's JoinFS in the session: Pia's event log shows the ATIS with its letter; Ben changes the letter,
Pia's log shows the new one within a minute; Ben disconnects the ATIS, Pia's log shows it gone.

---

### Stage 4. `.atis`

**Story.** *As Pia, I type `.atis LSZH` and read Ben's ATIS; `.atis` lists the ATIS stations of the session.*

**Build** (§4.5): `AtisQuery`; the command and the `.help` line in `LiveChatSource`; the strings in the nine resx files.

**Tests:** `AtisQuery`: no argument, an airport (with a departure and an arrival ATIS), a callsign, lower case, spaces, no match.

**Check.** Pia's chat: `.atis LSZH`, `.atis lszh_atis`, `.atis`, `.atis EDDM` (no match); an ATIS of a controller on an older
build shows "no ATIS text received" (or is checked with the fake client started without `--atis-text`).

---

### Stage 5. Webhook

**Story.** *As Hank, my hub sends the TeamSpeak tool the list of the session's ATIS stations, and the tool opens the ATIS
channels.*

**Build** (§4.6): `AtisWebhookFeed`, the sending in `WebhookService`, the `GET` notice, the help text and `Old-Readme.txt`. The
release notes of the version it ships in: the `.atis` command, the webhook's new body (and that receivers must ignore a body
without `comsupdate`), and that hubs must be current. `.claude/CLAUDE.md`'s ATC entry points to this plan.

**Tests:** the exact JSON; the frequency text (with an 8.33 kHz frequency, the same text as `comsupdate` gives for that
frequency); sent on change and not on an unchanged list; the 300 s repeat; the empty list when the last ATIS goes; nothing at
start; a station without a frequency left out; one request at a time with the latest pending body.

**Check.** The hub on minion, this build, with `--comswebhookuri` pointing at anything that prints requests, and
`--websocketlog`: a body when Ben's ATIS comes, changes and goes, and every 5 minutes. With the TeamSpeak tool once its
developers have it: the channel opens with the text and goes with the ATIS.

## 6. Status and session rules

| Stage | State | Notes |
|---|---|---|
| 0 EuroScope answer | done, 2026-12-16 | Two instances on one PC, ATIS `ESDF_ATIS` (main `ESDF_TWR` on 118.100). The ATIS was announced: `#AAESDF_ATIS:SERVER:JB:0::7:100`, `%ESDF_ATIS:18110:4:0:7:56.26667:15.26500:0` (118.110 MHz, the ATIS frequency set in EuroScope, confirmed by the owner; facility 4 TWR, visibility 0, rating 7: an ATIS is known by its callsign only, as D4 has it). `$CQTEST_TWR:ESDF_ATIS:ATIS` was answered in the **`$CR` form**, in this order: `ATIS:V:UseAFV`, `ATIS:T:ESDF 161450Z 23008KT 7000 BKN006 08/07 Q1011 TEST`, `ATIS:Z:1900`, `ATIS:A:A`, `ATIS:E:5`. The letter comes after the text, and `E` counts every line, itself included. EuroScope answered a callsign its ATIS connection was never told of; whether it answers `SERVER` is stage 1's check. |
| 1 Capture | done, 2026-12-16 | The capture is `AtcAtisCapture` (`JoinFS/Atc/`), one per `_ATIS` connection; the choices the plan did not settle are in §4.2, "Details (stage 1)". Deviation, agreed by the owner: one existing test changed, `TheKeepAlive_GoesToBothConnections` (its fake ATIS now answers the question first; same assertions), because it ticks past the 5 s after which §4.2 asks as the main station. Open: whether EuroScope answers `SERVER`, and whether its `NEWATIS`/`NEWINFO` come after the new text is ready (else the poll brings it within 60 s): the check in §5. |
| 2 Wire | done, 2026-12-16 | Nothing sends the class. Deviations: §4.3's largest payload corrected to 1,018 (two 2-byte prefixes); `protocol.md` also updated in its introduction and §10.2; its §9.10 already states the repeat and drop rules of §4.4, so `implementation.md` §2 lists them as not implemented (stage 3 removes that). The codec reads a letter outside `A` to `Z` as none; it does not check one it writes. |
| 3 ATIS table | done, 2026-12-16 | Deviations: after an ATIS line the event log waits 5 s before the next (§4.4, "Details (stage 3)"; the review's finding); the capture's line cleaning moved to `AtisLines`, shared with the table, its behaviour unchanged. The check in §5 is open. |
| 4 `.atis` | done, 2026-12-16 | Deviation from §4.5's "each line of the text": blank lines and format characters are left out and a text is cut at 30 lines (§4.5, "Details (stage 4)"), which settles stage 3's note on what a peer's text can hold. `.atis` also shows the ATIS of an ignored pilot: the list does not say whose a station is, and the plan does not ask for it. The check in §5 is open. |
| 5 Webhook | done, 2026-12-16 | From stage 3: `AtisVersion` can move on every tick (a peer that changes its letter), so §4.6's one request at a time is the only limit on how often the list is sent. From stage 4: the line rules of §4.5 are the chat's only; the table's text still has blank lines and format characters. Deviations: the one-at-a-time rule is `LatestBodySender` beside the feed, not code in `WebhookService`, so that the tests see it; the release notes are in `Release-26.9.md` (26.9 is not tagged yet). Choices the plan did not settle are in §4.6, "Details (stage 5)". Tried on one PC with a CONSOLE build made for x64, the fake client and a local listener: the ATIS came as two bodies (without text, then with it) and left as the empty list; the 300 s repeat was not waited for. The check in §5 is open, and so is giving §4.6 to the TeamSpeak tool's developers before this ships (R3). |

Rules for a session (as in `atc-fsd-plan.md` §6):
1. Start from the stage's prompt in §8 and read what it lists, nothing more.
2. Take the lowest open stage. Write "claimed, <date>" in its row before coding. A row with a resume note is continued, not
   started again.
3. Build exactly the stage: no part of a later stage, no stage split in two, no decision of §3 re-opened.
4. Something the stage needs but the plan does not say: choose the simplest thing that fits §4, and write it into §4 in the
   same commit. Something that contradicts §3 or §4, or a "stop and report" case: commit nothing, write a resume note in the row,
   and report to the owner.
5. One commit per stage, `Stage N of atis`, with the row set to "done, <date>" and every deviation written in the Notes column
   and, if it moves work, in the row of the stage that takes it. A session that ends before its stage is done commits nothing
   and leaves a resume note in the row: what is done, what is next, which test is red.
6. Before the commit: `dotnet test JoinFS.Tests/JoinFS.Tests.csproj -c FS2024-Debug -p:Platform=x64` passes, and
   `dotnet build JoinFS\JoinFS.csproj -c <configuration>` succeeds for FS2024, FS2020, FSX, P3D, XPLANE and CONSOLE. A build
   that fails on a locked `obj` file (a running JoinFS): `dotnet build-server shutdown`, then build again. Any other failure is a
   failure.
7. `XPlane.cs`, `JoinFS-XP/` and the legacy wire are not touched; no golden fixture is regenerated.
8. The report is at most 250 words and ends with the next stage's prompt from §8.

## 7. Risks and open questions

| # | Risk or question | Handling |
|---|---|---|
| R1 | EuroScope does not answer ATIS queries, or not from `SERVER`. | Stage 0: it answers, in the `$CR` form, even a callsign it does not know. `SERVER` is stage 1's check; the fallback asks as the main station. If neither answers: stop and report. |
| R2 | EuroScope's ATIS sends no usable frequency in its `%` (stage 10's open question 4). | Closed by stage 0: its `%` carries the frequency (`18110`, 118.110 MHz). A station without one is still shown by `.atis` and left out of the webhook. |
| R3 | A receiver of `--comswebhookuri` that only knows the pilots' `comsupdate` entries fails on the ATIS entries (D2). | §4.6 and the release notes say an entry with `online` is an ATIS station; the TeamSpeak tool's developers get §4.6 before stage 5 ships. |
| R4 | A hub or relay of an older build does not pass class 25 (as atc-fsd R4). | Pilots behind it see "no ATIS text received". The hub that runs the webhook must be this build; minion is updated for stage 5's check. |
| R5 | The COM frequency comes from the simulator as a float, the ATIS frequency from FSD in kHz; both must give the same text. | One formatter for both; stage 5 tests an 8.33 kHz frequency. |
| R6 | A real ATIS longer than 1,000 bytes. | Cut at whole lines and logged once per station. If it happens in practice: a version 2 of the class, with segments. |
| R7 | A text changed without a new letter reaches the others up to 60 s late (the poll). | Accepted. |
| Q1 | The controller info of main stations (`.atis LSZH_TWR`). | Next plan. The slot field and D4's `_ATIS` check are where it would start. |
| Q2 | The same list on the hub's WebSocket feed. | Ask when a consumer needs it. |
| Q3 | `comsupdate`'s own problems: `GET` sends no body, its requests are fire-and-forget (two can arrive out of order), and `FormatFreq` follows the hub's culture (`128,525` on a German system). | Not this plan; the ATIS bodies avoid the first two its own way (§4.6) and uses the same formatter, so the two always agree. |

## 8. Starting a session

One fresh session per stage. The owner switches the session to the stage's model (`/model sonnet`), pastes the stage's prompt
and nothing else. A session that continues a stage after a resume note gets the same prompt again. Each report ends with the
next prompt (§6 rule 8); this list is the copy for when it does not.

| Stage | Session | Review before the commit | Why |
|---|---|---|---|
| 1 Capture | Sonnet | the session's own, against the existing gateway tests | Bounded by §4.2 and the stage 0 lines; the existing `AtcGateway` tests guard the routing it must not change. |
| 2 Wire | Sonnet | one Opus reviewer subagent | It changes the wire. A mistake there reaches every other build, and a golden test made by running the code proves nothing. |
| 3 ATIS table | Sonnet | one Opus reviewer subagent | It decides what a peer may claim (the trust and expiry rules): the network part of the code, where mistakes are cheap to find in review and costly in the field. |
| 4 `.atis` | Sonnet | the session's own | Plain code and strings; the eight translations need a model that writes those languages well, so not Haiku. |
| 5 Webhook | Sonnet | the session's own | The contract is §4.6, and an exact JSON test pins it. |

The reviewer subagent (stages 2 and 3) is started by the session with the model `opus`. It reads `git diff` and only the plan
sections the stage's prompt lists, runs the tests once, builds nothing else, and reports in at most 250 words. The session
checks every fix it proposes against the tests and the diff itself. A second review happens only if a fix is substantial.

**Stage 1: Capture** (Sonnet)

```
Implement stage 1 (Capture) of docs/ATC/atis-plan.md.
Read §6 first and follow its rules: claim the row, or continue its resume note.
Then read only: §3, §4.1, §4.2, stage 1 in §5, the stage 0 row in §6; docs/ATC/atc-fsd-plan.md §4.2 and §4.3;
in docs/ATC/FSD-protocol.md the sections on ATIS, NEWINFO and NEWATIS.
Code to start from: JoinFS/Atc/AtcGateway.cs, JoinFS.Fsd/FsdMessages.cs, the IAtcMesh interface in
JoinFS/Session/AtcSession.cs, JoinFS.Tests/Atc/AtcGatewayAtisTests.cs, JoinFS/util/fake_fsd_client.py.
AtcSession only stores what SetLocalAtis gets: it sends nothing before stage 3.
Outside an open question, every line must go where it went before: the existing AtcGateway tests pass unchanged.
Review: your own, against the diff; no reviewer agent.
Report in at most 250 words: what works, tests added, deviations, what the evening check should look at;
end with the prompt for stage 2 from §8.
```

**Stage 2: Wire** (Sonnet, one Opus review)

```
Implement stage 2 (Wire) of docs/ATC/atis-plan.md.
Read §6 first and follow its rules: claim the row, or continue its resume note.
Then read only: §3 (D1, D7, D8), §4.3, stage 2 in §5; docs/network/jfp2/implementation.md §4 and §5;
in docs/network/jfp2/protocol.md §3.3, §9.7, §9.9, Appendix A.19 and Appendix C.
Code to start from: JoinFS.Messages/MessageClasses.cs, JoinFS.Messages/Messages/AtcMessages.cs,
JoinFS.Messages/Codecs/AtcCodecs.cs, JoinFS/Net/Protocols/Jfp2/Jfp2Profile.cs, the CanCarry of
JoinFS/Net/Protocols/Legacy/LegacyPlugin.cs, JoinFS.Tests/Jfp2/AtcHelloGoldenTests.cs and AtcCodecTests.cs.
Never regenerate a golden: A.18 and A.19 keep their bytes. Write the bytes of A.20 and of the AtcAtis body by hand
from the specification first, then make the code match them.
Nothing sends the class in this stage.
Review: before the commit, start one reviewer subagent with the model opus. It reads git diff and only the sections above,
runs the tests once, builds nothing else, and reports in at most 250 words. Check every fix it proposes yourself.
Report in at most 250 words: what works, tests added, deviations, what the review found;
end with the prompt for stage 3 from §8.
```

**Stage 3: ATIS table** (Sonnet, one Opus review)

```
Implement stage 3 (ATIS table) of docs/ATC/atis-plan.md.
Read §6 first and follow its rules: claim the row, or continue its resume note.
Then read only: §3 (D1, D4, D7, D8), §4.4, stage 3 in §5; docs/ATC/atc-fsd-plan.md §4.4 to §4.6.
Code to start from: JoinFS/Session/AtcSession.cs, the AtcStation and AtcRelay handling and the peer events in
JoinFS/Network.cs, JoinFS.Tests/Session/AtcSessionTests.cs and SessionFakes.cs, JoinFS.Tests/Net/AtcStationMeshTests.cs.
Everything runs on the app thread; events are raised from AtcSession.DoWork, never inside the call that caused them.
Review: before the commit, start one reviewer subagent with the model opus. It reads git diff and only the sections above,
runs the tests once, builds nothing else, and reports in at most 250 words. Ask it to check above all what a peer can
make this node show. Check every fix it proposes yourself.
Report in at most 250 words: what works, tests added, deviations, what the evening check should look at;
end with the prompt for stage 4 from §8.
```

**Stage 4: `.atis`** (Sonnet)

```
Implement stage 4 (.atis) of docs/ATC/atis-plan.md.
Read §6 first and follow its rules: claim the row, or continue its resume note.
Then read only: §3 (D4, D5), §4.5, stage 4 in §5.
Code to start from: JoinFS/Live/LiveChatSource.cs (the .help command and how it reads under conch), the Atis list
of JoinFS/Session/AtcSession.cs, and the .help strings in JoinFS.UI/Resources/Strings.resx and its eight translations.
Put the matching in JoinFS/Atc/AtisQuery.cs with its tests; LiveChatSource only reads, calls it and formats.
Translate the new strings into the eight languages yourself, in the tone of the existing ones.
Review: your own, against the diff; no reviewer agent.
Report in at most 250 words: what works, tests added, deviations, what the evening check should look at;
end with the prompt for stage 5 from §8.
```

**Stage 5: Webhook** (Sonnet)

```
Implement stage 5 (Webhook) of docs/ATC/atis-plan.md.
Read §6 first and follow its rules: claim the row, or continue its resume note.
Then read only: §3 (D2, D3), §4.6, stage 5 in §5.
Code to start from: JoinFS/WebhookService.cs, the -comswebhookuri and -comswebhookmethod options and their help text
in JoinFS/Program.cs, JoinFS/libs/CONSOLE/Old-Readme.txt, the newest file in Readmes/, the ATC entry of .claude/CLAUDE.md.
§4.6 is a contract with another team: a test pins the JSON byte for byte. If the code cannot follow §4.6 exactly,
stop and report; do not change the format.
WebhookService is CONSOLE only: the CONSOLE build is the one that compiles it.
Review: your own, against the diff; no reviewer agent.
Report in at most 250 words: what works, tests added, deviations, what the owner's check on the minion hub should
look at. This is the last stage: say so, and list the evening checks of stages 1 to 5 that are still open.
```
