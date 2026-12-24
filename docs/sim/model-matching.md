# Model matching

How JoinFS decides which installed model stands in for a remote aircraft. There is one engine (`CombinedMatcher`); the former Classic engine and
its `--classicmatching` parameter were removed (the parameter is still accepted, ignored and logged, so old shortcuts keep starting JoinFS). Where this page still compares with "JoinFS today", it describes that former engine for reference.

## Where it lives

| What | Where |
|---|---|
| Entry point (unchanged signature) | `Substitution.Match(...)` builds a `MatchRequest` and calls `Substitution.Resolve` |
| Engine | `Substitution.Resolve` -> `MatchWithNewEngine` |
| Default models | `Matching/DefaultClass.cs` (classes, typical types, fallback chain), `Matching/DefaultModelPicker.cs` (automatic choice), `Substitution.DefaultModel` / `AutomaticDefaults` |
| New engine | `JoinFS/Matching/`: `CombinedMatcher`, `SimilarityScorer`, `SpecResolver`, `ModelSpecCache`, `AirlineResolver`, `ReferenceSpecs`, `IdentityScorer` |
| Identity signals | `Substitution.ScoreCandidate` (the new engine passes the typerole as a weak hint: no -240) |
| Reference data | `Resources/aircraft-specs.json` (embedded), `XPMP2_Doc8643.dat`, `ICAO_Airlines.dat` (`XPMP2_related.dat` is shipped to X-Plane for the XPMP2 plugin only; the matcher does not read it) |
| Measured data | read during the model scan from each model's `aircraft.cfg` / `flight_model.cfg` / `engines.cfg` (`MeasuredSpecsReader`); cached in `specs - <sim>.txt` (`SpecCacheFile`) |
| X-Plane | CSL `ICAO` / `AIRLINE` / `LIVERY` lines now give models an ICAO type and airline (`XsbEntry`); XPMP2 still makes the final CSL choice in the plugin |
| Tests | `JoinFS.Tests`: `NewMatchingEngineTests`, `DefaultModelTests`, `NewMatchingEnginePerformanceTests`, `MeasuredSpecsReaderTests`, `SpecCacheFileTests`, `XsbEntryTests` |

Constraints kept: no change to the network protocol, recordings or plugin interfaces; no new typeroles; the enums are append-only; the
`models - <sim>.txt` and `matching - <sim>.txt` formats are unchanged (measured data goes into the separate `specs - <sim>.txt`).
Livery is used only where `Match` already receives it (FS2024); on every other build matching works on the aircraft title.

## Extending the aircraft data

`Resources/aircraft-specs.json` holds facts per ICAO type (span, length, weight, engines, cruise speed, gear, manufacturer), curated aliases for wrong
type tags (`500E` -> `H500`) and title hints that identify untagged models. To add or correct a type: edit the row, keep every designator valid in Doc8643
(a test checks that), run the tests. Values are compiled from public specifications and still to be verified row by row against type-certificate data
sheets; do not copy text or tables from any source. A measured value from a model's own files always outranks a reference row.

### Your own rows: `aircraft-specs.user.json`

An optional file of the same name pattern and **exactly the same JSON format** can sit in the JoinFS storage folder next to `models - <sim>.txt` (`%LOCALAPPDATA%JoinFS-<Simulator>aircraft-specs.user.json`). It is read when the new engine is built (restart JoinFS after editing) and merged over the bundled data by `ReferenceSpecs.WithUserOverrides`:

- A type designator found in both: only the user row is used (it replaces the bundled row completely, including aliases and title hints). A new designator is added.
- Aliases stay unique and official designators still rule: a user alias that is an official Doc8643 designator, the designator of any row, or already used by an earlier user row is dropped; a user alias wins over the same bundled alias on another row.
- Nothing is fatal: an unreadable file, a row without `icao` or a duplicate designator is skipped, the bundled data stays, and one message names the first problems.

Tests: `ReferenceUserOverridesTests` (merge rules, rejected aliases, bad files, uniqueness on the real data, and an end-to-end match changed by a user file).

Bundled alias rules: an alias is never an official Doc8643 designator; family names such as `B747`, `B787`, `B777`, `A330`, `A340`, `A350`, `B767`, `B757`, `B727` are aliases of the family's most common variant.

The remainder of this document is the rule set as implemented.

---

**Order of execution (Combined):**

1. Tier 1 - Substitute, on the request exactly as sent. A hit ends the match.
2. Tier 2 - Original, on the request exactly as sent. A hit ends the match.
3. Correct the request: type tag (alias, punctuation), airline, typerole (section 2). Notes are added to the matching steps.
4. Tier 3 - score every installed model: identity signals, physical similarity, near-identical bonus, same-manufacturer bonus.
5. Plausibility gate, acceptance, deterministic ordering. The best acceptable model wins.
6. Tier 4/5 - the default model of the aircraft's class, then of related classes, else the last resort (an implausible model is refused).

## Contents

1. [Inputs](#1-inputs)
2. [Correct the request before scoring (Combined only)](#2-correct-the-request-before-scoring-combined-only)
3. [Tier 1 - Substitute](#3-tier-1---substitute)
4. [Tier 2 - Original](#4-tier-2---original)
5. [Tier 3 - scoring](#5-tier-3---scoring)
6. [Physical similarity](#6-physical-similarity-combined-only)
7. [Plausibility gate and acceptance](#7-plausibility-gate-and-acceptance)
8. [Ordering](#8-ordering-combined-only)
9. [Tier 4/5 - Default and last resort](#9-tier-45---default-and-last-resort)
10. [Where physical data comes from](#10-where-physical-data-comes-from)
11. [Integration constraints (no JoinFS protocol change)](#11-integration-constraints-no-joinfs-protocol-change)
12. [What Explain Match shows](#12-what-explain-match-shows)

---

## 1. Inputs

**The request** (the remote aircraft): title, livery, ICAO type, ICAO airline, `atc_airline` (optional), class code, WTC,
typerole, registration. From an Explain Match report, a debug bundle, `--icao/--title/...` options, or a mix (options override).

**The installed models** (`models - <sim>.txt`): title, livery/variation, ICAO type, WTC, ICAO airline, class code, registration
(`atc_id`), typerole, folder. Optionally enriched with measured data from `aircraft.cfg` / `flight_model.cfg` (`--sim-folder`)
or live from the simulator (`--simconnect`).

**Reference data** (`data/`): `Doc8643.dat` (type to class code, WTC, manufacturer), `aircraft-specs.json` (size, weight, speeds,
engines per ICAO type, aliases, title hints), `ICAO_Airlines.dat` (airline code, IATA code, name). There is no list of aircraft families any more:
how alike two aircraft are is decided by their data (section 6).

**JoinFS settings** (`matching - <sim>.txt`): the user's substitutions (title to model) and the default models the user set per aircraft class (`Default:<class>`).

If the class code is missing, it and the WTC are looked up from the ICAO type in Doc8643.

For a **manual request** (no report) without `--typerole`, the typerole is derived the way JoinFS derives it for models: `L1P` SingleProp, `L2P` TwinProp, `L4P`/`L4T` FourProp, helicopters Rotorcraft, medium/heavy twin-jets Airliner (plus, where JoinFS has no role: 3 prop engines `L3P`/`L3T` -> TwinProp, 5 or more `L6P`... -> FourProp). Nothing derivable: SingleProp. A report's own typerole is never replaced.

---

## 2. Correct the request before scoring (Combined only)

Wrong tags are common, so the Combined engine repairs them - but **only after Tier 1 (Substitute) and Tier 2 (Original) have run on the request exactly as it was sent**. A user's substitution or an exact installed title is an explicit choice and is never second-guessed; the corrections apply only when matching reaches the scoring tiers (Tier 3 onward). **The report always shows what was asked for**
(`MD11F`, `FEDEX`); the corrections are listed in the matching steps and the "Why this model" section, and the corrected values
are what the scoring tiers below work with. JoinFS today works on the raw values.

The corrections run in the order of the subsections below: type, then airline, then typerole.

### 2.1 ICAO type

If the type is an **alias** in `aircraft-specs.json` (`500E` -> `H500`, `MD11F` -> `MD11`,
`DA20` -> `DV20`), it is replaced by the aliased type. An official ICAO designator always rules: an alias is never applied to a tag that is a Doc8643 designator, and a test fails if the data declares such an alias. Punctuation and spaces are ignored when looking a tag up (`JU-52` -> `JU52`,
`B 738` -> `B738`). Unknown tags without an alias stay as they are.

### 2.2 Airline

atc_airline (`FDX`) and icao_airline (`FEDEX`) are often mixed up, and the operator is often only in the title (`FedEx N234234`).
`AirlineResolver` settles the airline, **only accepting unambiguous results**:

1. The ICAO airline is a known 3-letter code in `ICAO_Airlines.dat`: keep it. (Not guessed.)
2. Otherwise, for the ICAO-airline value first, then the `atc_airline` value, the first rule that gives **exactly one airline** wins:
   1. it is a known ICAO airline code;
   2. it is a 2-letter IATA code that exactly one airline has (`FX` -> `FDX`);
   3. it equals an airline name or callsign once case, punctuation and generic words (Air, Airlines, Airways, Express,
      International, Cargo, Ltd, ...) are ignored (`FEDEX`, `FedEx` -> "FedEx Express" -> `FDX`);
   4. full-text search: it (4+ letters) appears as a whole word in the name of exactly one airline.
3. Otherwise the title and livery are searched for the longest airline name (4+ letters, up to three words) that identifies exactly one airline.
4. Otherwise nothing is changed.

A **lookup** (rules 2.1-2.3: an ICAO code in the wrong field, a unique IATA code, an exact name/callsign) is trusted and scores the full airline points; a **guess** (rule 2.4, a word found in an airline name, and rule 3, a name found in the title/livery) is marked *guessed* and its airline points are multiplied by 0.2 (see [5](#5-tier-3---scoring)). A value that is ambiguous
("Pacific" matches several airlines) is never used.

When the (corrected) airline is a valid ICAO code but **no installed model carries it**, a step says so (`'SAA' (South African
Airways) ... no installed model carries it`): the airline signal cannot score then, and the choice rests on type, class, WTC and similarity.

### 2.3 Typerole - the class code overrules it

Not every aircraft has a fitting typerole (JoinFS has none for a tri-motor), while the class code (given, or looked up from the ICAO
type) always describes the airframe. When a role can be derived from the class code (see section 1) and differs from the stated typerole,
the derived one is used and a note says so. The report's Requested column shows the role that was used with the stated one for reference (`Airliner (stated: SingleProp)`). In scoring, the typerole stays a **weak hint**: the Combined engine gives +15 for an equal role and **never applies the -240 mismatch penalty** (JoinFS today keeps it). No new typeroles are introduced; the Doc 8643 class code and the physical features carry what the roles cannot express.

---

## 3. Tier 1 - Substitute

If the user has a substitution for the request's **title** (Settings > Model Matching) and the target model is installed (with the
livery, when the request has one), that model is the result: `MatchType.Substitute`. If the target is not installed the step is
noted and matching continues.

## 4. Tier 2 - Original

If an installed model has **exactly the requested title** (and livery, when given): that model is the result: `MatchType.Original`.
When the title is installed but not with that livery, the report lists the installed liveries.

Both tiers are identical in both engines and use the request as sent (uncorrected). The corrections of section 2 come after them.

---

## 5. Tier 3 - scoring

Every candidate gets a score as the sum of independent signals (`Substitution.ScoreCandidate`):

| Signal | Points | Condition |
|---|---:|---|
| ICAO type | **+200** | same ICAO type (case-insensitive) |
| ICAO airline | **+100** | same airline code |
| Class code | **+60** | same 3-character class code (e.g. `L2J`) |
| ... engine count | +20 | additionally, same middle character |
| ... engine type | +20 | additionally, same last character |
| WTC | **+40** | same wake category |
| Typerole | +15 | same typerole |
| Typerole mismatch | **-240** | typerole differs **and** the ICAO type is not an exact match (cancels coincidental airline + class + WTC = 240). Combined: **never applied** - the typerole is only a weak hint (+15 when equal); the class code, the similarity and the plausibility gate decide |
| Registration | +15 | equals the model's `atc_id` (letters/digits only) |
| Registration (weak) | +5 | model has no `atc_id` but title/livery contains the registration |
| Title prefix | +min(n, 25) | shared start of the titles, n = common characters, only when n >= 4 |
| Livery word | +1 | first livery word of 4+ letters that appears in the model's livery |

**Aircraft families are gone.** Earlier the Combined engine gave +120 to a type in the same `related.dat` family (`A318 A319 A320 A321 ...`). That list is no longer
read: the bonus beat a livery-correct airliner of another make (an A388 of Emirates lost to any 747 for a B748). Closeness now comes from the data (section 6,
*near-identical bonus*), and for airliners the airline comes first (section 8).

**Untagged models (Combined only):** a model with no ICAO type at all whose title names the requested type through a title hint (`S12-G: Passengers` for
a Stemme S12) is the aircraft itself. It earns type, class and WTC points at `TitleInferredTypeFactor` = **75%** (150 / 75 / 30), via the class code and WTC
Doc8643 lists for that type.

**Guessed values** are worth a fifth: when the model's ICAO type was guessed, ICAO type, class code and WTC points are
multiplied by **0.2**; when the airline was guessed (on the model **or** resolved from a wrong field on the request), the
airline points are multiplied by 0.2.

**Candidate pool (JoinFS today):** installed models sharing the ICAO type, the class code, the loose category (first and third
class character), or the typerole; if that pool is empty, all installed models. The best score wins if it is at least **20**
(`MinMatchScore`). The match type is `Icao` (same ICAO type), `Category` (same class code), else `Auto`.

**Candidate pool (Combined):** *all* installed models are scored with the same signals, then the similarity below is added.

---

## 6. Physical similarity (Combined only)

Aim: replace a missing 747-8 with a 747-400 and never with a Cessna. Each candidate and the request get a set of physical
features; **a feature only counts when both sides know it** (no guessing, no penalty for unknown data).

| Feature | Weight | Distance (0 = identical, 1 = completely different) |
|---|---:|---|
| Weight (MTOW) | 3.0 | log ratio, saturating at a factor 4 |
| Wing span (rotor diameter) | 2.0 | log ratio, saturating at a factor 2 |
| Length | 1.5 | log ratio, saturating at a factor 2 |
| Cruise speed | 2.0 | log ratio, saturating at a factor 2 |
| Engine count | 2.0 | same 0, one apart 0.6, more 1.0 |
| Engine type | 2.0 | same 0 (a pure glider is engine type *none*, 0 engines); piston/turboprop 0.5; turboprop/turboshaft 0.4; turboprop/jet 0.6; piston/turboshaft 0.7; piston/electric 0.4; jet/turboshaft 0.9; otherwise 1.0 |
| Wing position | 1.0 | same 0; mid vs high/low 0.5; rotor, biplane or high vs low 1.0 |
| Landing gear | 1.5 | same 0; tricycle/taildragger 0.6; floats vs wheels 0.8; otherwise 1.0 |

- **Score** = sum over compared features of weight x (1 - distance) / sum of compared weights (0 to 1).
- **Confidence** = compared weight / total weight of all features (0 to 1). Little data means low confidence. Exception: when no size feature (weight, span, length) could be compared, confidence is measured against engine count + engine type + gear only (the features that then decide), so a complete engine/gear comparison counts as full confidence.
- **Similarity points** = round(100 x score x confidence) - at most 100, i.e. between an airline match (100) and an ICAO type (200).

**Same-manufacturer bonus (+40):** the candidate's manufacturer equals the request's (curated reference, then Doc8643, normalized),
both are rotorcraft or both fixed wing, **and** the size is similar: weights within a factor **2.5**, or (without weights) spans within **1.6**.
So an R22 beats another make as stand-in for an R44, and a Cessna 172 never borrows a Citation. The bonus is not given to gated candidates.

**Near-identical bonus (Combined only):** up to **+60** (`NearIdenticalMax`) for aircraft that are almost the same: 0 at a similarity score of **0.8** (`NearIdenticalFrom`), rising smoothly
(smoothstep) to the maximum at identical data, times the confidence, and only when the confidence is at least **0.75**. It replaces the flat family bonus. It is not given to gated candidates
or to collapsed designators (GLID, GLIM ...), where the title decides.

**Combined score** = identity score (section 5) + similarity points + near-identical bonus + same-manufacturer bonus.

---

## 7. Plausibility gate and acceptance

A candidate is **excluded** ("implausible") regardless of score when

- one is a rotorcraft and the other is fixed wing, or
- the weights differ by more than a factor **8**.

Excluded candidates are not ranked and cannot win.

The best candidate is **accepted** when its combined score is at least **20** (`MinMatchScore`) and, if the comparison had any data
(confidence > 0), either its similarity score is at least **0.5** or its ICAO type matched exactly. If nobody qualifies the
engine goes on to the default tier. The match type is set as in section 5.

---

## 8. Ordering (Combined only)

Candidates are sorted deterministically, so the same inputs always give the same answer:

1. non-excluded before excluded,
2. **livery first (airliners):** a model of the requested airline that is at least **80 %** alike (similarity score >= `NearIdenticalFrom`) before every model without that airline - the exact
   ICAO type included. The airline must be certain: a known ICAO code that was reported (not guessed from the title), or the prefix of a callsign such as `UAE123` (a registration
   like `N748UA` never counts). Both the requested and the installed type must be airliners: fixed wing, not a collapsed designator (GLID ...), not a glider, balloon or airship,
   and not in the light wake category (Doc8643 `L`; the weight is used only when there is no wake category). GA, helicopters, balloons, gliders and motor gliders keep "exact type first",
2. higher combined score,
3. higher similarity score,
4. title, then variation (ordinal alphabetical).

---

## 9. Tier 4/5 - Default and last resort

Defaults are kept per **aircraft class**, not per typerole (`DefaultClass`):

| Kind | Keys |
|---|---|
| Folded designators | `GLID`, `GLIM`, `BALL`, `SHIP`, `UHEL`, `GYRO`, `ULAC` |
| Fixed wing | `L1P`, `L2P`, `L1T`, `L2T`, `L2T/M` (regional turboprop), `L4T` (3+ propellers), `L1J`, `L2J/L` (light jet), `L2J`, `L2J/H` (wide-body), `L3J`, `L4J`, `L4J/J` (A380) |
| Helicopters | `H1P`, `H1T`, `H2T` |

The wake category only splits where it means size (H/J jets, M turboprops, L jets); Doc 8643 gives the Citation CJ4 the A320's L2J/M, so it cannot
pick a business jet. A remote aircraft's class: its folded designator (directly or through the alias table), else its class code (sent, or from
Doc 8643) with the wake category, else its typerole.

1. **Default:** the default of that class - the one the user set (`Default:<class>` in the matching file), else the automatic choice - used when it
   is installed and not implausible: `MatchType.Default`. When the user's default is implausible for the aircraft, the automatic one of the same
   class is tried. Otherwise the related classes are tried in order (GLID <-> GLIM, UHEL -> H1P -> H1T,
   L2J -> L2J/L, L2J/H, L3J ...); gliders and motor gliders finally try a light single (`L1P`), a microlight aeroplane goes straight to it;
   gyrocopters and microlight helicopters try the helicopters, lightest first (H1P, H1T, H2T); balloons and airships try nothing else.
2. **Last resort:** **refused**; no model is better than an implausible one (a light single for a wide-body). The report says so.

**Automatic choice** (`DefaultModelPicker`), recomputed whenever the model list or a learned tag changes, never written to the matching file.
Only models with a recognised designator (directly or through an alias) take part, and only when their measured data does not contradict it
(plausibility gate, engine kind). In each class, in this order: a tag that was read (cfg, CSL package, live) before a tag guessed from the title (only FS2024 guesses); a guessed tag that is
an ordinary word (`BABY`, `HAWK`) only counts when the title also names the type by its reference row or manufacturer; a title that names the
aircraft before one that only carries the tag (the ApronLife jetway helper tagged B772); the class' typical types in order (C172, C152, C182, PA-28 ...;
A320 family before B737 family ...); then physical similarity to the most typical type; then title and variation. A class without a fitting model
has no default - there is no "first model in the list".

Old typerole defaults (`Default SingleProp`, `Default Airliner L2J M`, in any UI language) are removed from the matching file on load.

---

## 10. Where physical data comes from

Best source first, per feature (`SpecResolver`); the report shows the source of every value.

For the **request** (remote aircraft):

1. Public reference for its ICAO type (after alias correction).
2. If the type has no entry: the type inferred from the title - the longest of the title hints / names / ICAO code / aliases of any
   reference entry that appears as a whole word in the title.
3. Coarse values derived from the class code and typerole (engine count, engine type, rotor) - low confidence. Confidence is always measured against all features, so a type known only by its class code ("1 piston engine") never outranks one whose size and speed were compared. A model with only such coarse values (no reference data, no measured values) was not compared at all: it gets **no similarity points** and no near-identical bonus, and can still win on its identity (class code, weight class, role).

**Aircraft without an ICAO designator** (Wright Flyer, Spirit of St. Louis, Do X, Latecoere 631, Boeing 307, Gee Bee ...) have reference rows with a
pseudo key (`X-...`, flagged `nonIcao`) and are found by step 2, the title. That works for the request and for installed models alike; their
type tag in the simulator is usually blank or `ZZZZ`.

For an **installed model**:

1. Measured values: live from the simulator (SimConnect), else from its `aircraft.cfg` / `flight_model.cfg` (span, weight, speeds, engines).
2. Missing values from the public reference for its ICAO type, or the type inferred from its title and livery.
3. Coarse class-code values; a model whose typerole is Glider and has no class code is a glider: no engine, not a rotorcraft.

**Manufacturer** comes from the curated reference, else the majority maker for the type in Doc8643, else the cfg; Doc8643
outranks the cfg because add-on authors often put the wrong value there (for example the type code).

---

## 11. Integration constraints (no JoinFS protocol change)

Everything above works with what JoinFS already has, so merging it into JoinFS needs **no change to the network protocol, recordings or
plugin interfaces**:

- **No new typeroles.** The typerole IDs are untouched; the Combined engine only *reads* the existing ones and derives an existing role from
  the class code. Its typerole is a weak hint (+15).
- **`MatchRequest` / `Model` carry nothing new on the wire.** `atc_airline` is optional local input (not sent by remote clients),
  `IcaoAirlineGuessed` / `TyperoleDerived` are local flags, and `EngineKind.None` (gliders) exists only inside this matcher.
- **Data is local:** `aircraft-specs.json` and `ICAO_Airlines.dat` are read from files next to JoinFS; models keep their
  existing fields (title, livery, ICAO type, WTC, airline, class code, registration, typerole).
- **Tiers 1 and 2 (Substitute, Original) and the JoinFS file formats (`models - ...txt`, `matching - ...txt`) are unchanged.**

## 12. What Explain Match shows

Explain Match (right-click a remote aircraft) shows the trace the selected engine produced: the requested-versus-matched attribute grid with the
points each attribute earned, the matching steps (every tier in order, with the request corrections that were applied - type alias, airline
resolution, typerole from the class code - and the "no installed model carries this airline" note), and the best other candidates with the reason for
each score (identity signals, similarity, same-manufacturer bonus). The requested type and airline are always shown as received;
corrections appear in the steps. The trace is plain text built in English. Dedicated dialog sections (feature-by-feature table) are future work and
need localized strings in every language.
