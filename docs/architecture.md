# Architecture and Design

> **Vision:**
> Build a simulator-agnostic telemetry and race strategy platform that continuously improves through
> collected data. The platform is **data-driven first**, **machine learning second**, and
> **AI-assisted third**.

This document is the design rationale for the platform — what it is meant to become and why it is
shaped the way it is. For how to actually run it, see [development.md](development.md).

---

## Project Goals

The platform should:

- Support multiple racing simulators.
- Collect and store raw telemetry.
- Analyze historical races.
- Predict tire degradation.
- Predict optimal pit windows.
- Estimate undercut/overcut opportunities.
- Compare different strategy algorithms.
- Eventually train Machine Learning models.
- Provide live strategy recommendations through an AI race engineer.

The important design philosophy is:

> **Raw data is permanent. Intelligence is replaceable.**

---

## High-Level Architecture

```
                +----------------------+
                |   Racing Simulator   |
                | (RaceRoom, ACC, etc) |
                +----------+-----------+
                           |
                     Telemetry API
               (Shared Memory / UDP)
                           |
                           |
                +----------v-----------+
                |   Sim Connector      |
                | (RaceRoom Client)    |
                +----------+-----------+
                           |
                 Canonical Telemetry Model
                           |
                           |
               +-----------v------------+
               | Local Telemetry Buffer |
               +-----------+------------+
                           |
                     Background Upload
                           |
                           |
          =====================================
                    Home Server (Proxmox)
          =====================================

                +-----------------------+
                | PostgreSQL Database   |
                +-----------+-----------+
                            |
                +-----------v-----------+
                | Analysis Engine       |
                +-----------+-----------+
                            |
                +-----------v-----------+
                | Strategy Engine       |
                +-----------+-----------+
                            |
                +-----------v-----------+
                | Machine Learning      |
                +-----------+-----------+
                            |
                +-----------v-----------+
                | AI Race Engineer      |
                +-----------------------+
```

### The live path

Everything above is the archive path: permanent, batched, and read long after the session. Alongside
it runs a second path with the opposite priorities, feeding a dashboard a race engineer watches
while the race happens.

```
   Gaming PC                          Home Server                     Anywhere
   ---------                          -----------                     --------

   Sim Connector
     |  60 Hz local car ---> Buffer ---> Upload --HTTP+key--> Ingest.<Sim> --> PostgreSQL
     |
     |  10 Hz whole field
     |   1 Hz slow channels (damage, flags, compounds)
     +--------------------> LiveOutbox --WS+key--> +----------------------+
                            (conflating)           | Web (live hub)       |
                                                   |  room registry       |--WS (open)--> Dashboard
   Second gaming PC ------------WS+key------------>|  tower + focus       |
                                                   |  lap accumulator     |
                                                   |  latest slow frame   |
                                                   +----------------------+
```

The collector publishes three rates, each sized for what it carries. The tower runs at a tenth of
the focus stream's rate because positions and gaps do not change between two 60 Hz frames. The slow
channels — damage, flags, tyre compounds, the pit window, incident points — run slower again, because
they move on the scale of a race. In both the collector's outbox and each viewer's queue, the slow
frame sits at the *bottom* of the priority ladder: a once-a-second message must never interrupt the
traces a race engineer is reading.

That channel used to carry the connector's own JSON document, untyped and re-parsed by every panel
that read it, with its simulator sentinels untranslated — so a damage panel rendering `-1` said the
car was fine when the truth was that nobody knew. Since #109 it carries the typed sample, and an
unreported channel is simply absent.

The two paths share only the connector that feeds them, and neither can stall the other. Three
properties define the live one, and each is the opposite of what the archive path does:

- **Conflating, not buffered.** Every hop keeps the newest frame and drops the rest. A live value
  is worthless the moment a fresher one exists, so a recovering socket must deliver the current
  race rather than a replay of where the cars used to be.
- **In memory, and mostly momentary.** No tables, no migrations, and a hub restart mid-race costs a
  reconnect rather than data — the archive path already keeps what is worth keeping forever. One
  thing does accumulate: `LapHistoryAccumulator` retains every completed lap per driver for the life
  of the room, because a stint only means anything as a sequence and a race engineer reading tyre
  degradation off five laps needs all five. It is bounded (512 laps per driver, drop-oldest, with a
  `truncated` flag on the wire) and forgotten when the room expires, so it is retention, not storage.
- **Open to read, keyed to write.** Anyone with the link can watch. Publishing needs a key, because
  a fabricated timing tower is indistinguishable from a real one to the person making a pit call
  from it.

Two hosts on the server rather than one: the auth postures are opposites, and bulk-COPY transactions
should not share a process with a latency-sensitive fan-out loop.

Opponent data is scoring-granularity only — position, gaps, lap and sector times, pit state. Pedals,
tyre pressure, tyre wear and the slow channels exist solely for the car a machine is driving. That
asymmetry is why several collectors in one session merge into one enriched view rather than
competing.

Lap history is the exception to that asymmetry, and deliberately so: it is accumulated from the
standings snapshot, which describes every car in the session, so a viewer can expand any driver's
row — not only one whose own machine is publishing. The accumulator is fed from the snapshot the
hub *selected*, not from whichever frame arrived, and records idempotently by lap number. That is
what keeps it correct when the selection switches between two publishers mid-race: a snapshot from a
client a lap behind reports a lap already recorded and produces nothing.

---

## Core Design Principles

### 1. Multi-Simulator First

Although development starts with RaceRoom, the backend should never depend on a specific simulator.

Instead:

```
RaceRoom
      \
ACC
       \
iRacing ---> Canonical Telemetry Model
       /
AMS2
     /
LMU
```

Every simulator only needs a connector.

---

## Canonical Telemetry Model

Every connector converts simulator-specific telemetry into a common format.

Example:

```text
Timestamp
Speed
Throttle
Brake
Steering
Gear
RPM
Fuel
Lap Number
Sector
Position
Wheel Speeds
Suspension Travel
Tyre Temperatures
Tyre Pressures
Tyre Wear
Track Position
```

These are the fields the analysis engine understands.

---

## Simulator Specific Data

Every simulator exposes unique telemetry.

RaceRoom may expose:

```
Push-to-pass
```

Another simulator may expose:

```
ERS
Hybrid Battery
```

Instead of changing the database every time:

```
Canonical Fields

+

Flexible Metadata (JSON)
```

Example

```json
{
    "ERSMode": 3,
    "HybridBattery": 0.72
}
```

A new simulator with fields nobody anticipated should cost a connector, not a migration.

That still holds for the **wire**: the collector posts the canonical model plus this JSON, whatever
the simulator is. The far side is simulator-owned. With storage split per simulator
([0001](decisions/0001-per-sim-storage.md)), RaceRoom projects its first-class push-to-pass, tyre
subtype, cut-track warning and damage leaves into typed nullable columns. Negative simulator
sentinels become `NULL`, while a real zero remains zero. Those known leaves are removed from the
stored JSON, which stays as the escape hatch for everything not yet promoted, so a brand-new channel
still costs nothing.

---

## Capability System

Each connector should expose capabilities.

Example:

```text
Supports Tyre Wear
Supports Brake Temperatures
Supports Fuel Flow
Supports ERS
Supports Damage
Supports Track Rubber
```

The strategy engine checks capabilities before using an algorithm.

Instead of:

```
if simulator == RaceRoom
```

Use:

```
if SupportsTyreWear
```

This keeps the system simulator-independent.

---

## Database Design

**PostgreSQL**, for three reasons specific to this workload:

- Native JSON columns, which the simulator-specific metadata above depends on.
- Indexing good enough to slice a large telemetry table by session, lap and time.
- TimescaleDB is an extension rather than a different database, so the time-series upgrade path
  stays open without a rewrite.

At the current estimated data rate (~20 MB for a 30-minute race), plain PostgreSQL should comfortably handle the workload for a long time.

The schema should be designed so that adopting TimescaleDB later is an optimization rather than a redesign.

---

## Database Tables

### Game Versions

```
Game Version
Telemetry API Version
Connector Version
```

There is no `games` table. **The database is the simulator** — one database per simulator, per
[0001](decisions/0001-per-sim-storage.md) — so a reference table naming which one would hold exactly
one row and answer a question nothing in this schema can ask. Which simulator a session claims is
still on the wire, and the ingest API checks it against the simulator it is configured for
(`Ingest:GameKey`), refusing anything else rather than storing it.

This changes nothing about the backend staying simulator-agnostic. It still never asks "is this
RaceRoom?" — it asks the capability system what the data supports.

Simulators change. A game update can silently alter units, add fields, or change
the meaning of an existing value.

Because **raw telemetry is immutable and permanent**, old data must remain
interpretable years later. That is only possible if every session records the
exact versions that produced it:

- The **game version** — the simulator build.
- The **telemetry API version** — e.g. RaceRoom's shared memory reports major/minor.
- The **connector version** — our own code that did the translation.

Benefits:

- Detect when a game update changed telemetry semantics.
- Exclude sessions collected by a connector with a known bug.
- Replay and recompute history correctly per version.
- Keep sessions from several game versions distinguishable, since one connector
  deliberately spans more than one — see
  [The RaceRoom shared-memory layout](development.md#the-raceroom-shared-memory-layout) for how a
  connector decides which game versions it can safely read.
- Compare data across game updates instead of silently mixing it.

This applies the same principle as algorithm versioning:

> Know which code produced which number.

---

### Drivers, Tracks and Cars

Plain reference tables that sessions point at, so a name is stored once and can be corrected in one
place:

```
Driver
Game
Sim Driver Id
Display Name

Track / Layout / Length

Car / Class / Manufacturer
```

One database holds sessions from several people, and their driving signatures are
exactly what the analysis layer exists to tell apart — one driver is hard on tyres
but light on fuel, another is the reverse. Attribution has to survive the obvious
failure: **players rename themselves.**

So identity is the **sim's own stable driver id**, not the display name:

- The **sim driver id** — a durable account id issued by the simulator. RaceRoom
  exposes one over shared memory; a rename does not change it.
- The **display name** — a mutable label, tracking the most recently seen name.
  The name used during a given session is recorded on the session itself, so
  renaming loses nothing.

A sim driver id used to be scoped by game, because ids are only unique within the simulator that
issued them and a RaceRoom user id would otherwise collide with a future iRacing customer id. That
scope is gone: the database is one simulator now, so there is nothing in it to collide with
([0001](decisions/0001-per-sim-storage.md)). What the scope bought — one human recognisable across
simulators — moved to the identity registry, which is asserted by a person rather than derived from
an id ([0002](decisions/0002-cross-sim-translator.md), built).

Sims that expose no driver id fall back to name matching — worse, but the only option available for
that source.

---

### Sessions

```
Session
Game Version
Driver
Player Name
Track
Car
Weather
Setup
Duration
Fuel Usage Rate
Tyre Wear Rate
```

**Fuel usage rate** and **tyre wear rate** are session rules, configured
independently — a session can run 3x tyre wear with fuel consumption switched off
entirely. They are recorded because they change what the data *means*: a lap at 4x
burns four times the fuel of the same lap at 1x, so two sessions run under different
rates are not comparable inputs to a fuel or degradation model. Buried in a JSON
blob they cannot be filtered or indexed on, which is what a training set needs.

Both are stored as the **sim's own raw rate code, untranslated** — the same
convention as `session_type` below. RaceRoom encodes them as `-1` = not available,
`0` = off, `1`–`4` = 1x–4x. The collector performs no analysis and does not know
which encoding is canonical; normalizing belongs to a later pass that knows which
sim produced the value. When querying, note that `-1` sorts below `0`: use
`> 0` to mean "the rate was on", not `>= 0`.

**Player name** is the display name reported for this session specifically. Since
`Driver` tracks the latest name, this is what keeps the historical one.

---

### Laps

```
Lap Number
Lap Time
Fuel Used
Average Speed
Maximum Speed
Quality Score
```

---

### Telemetry

High-frequency telemetry samples.

Example:

```
Timestamp
Throttle
Brake
Steering
Speed
RPM
Fuel
etc.
```

This is the largest table.

#### Reading stored laps

`GET /api/v1/sessions/{id}/telemetry?lap=1,3&channels=camberFl` returns the session ID
and a `laps` array, even for one lap. Supply `lap` exactly once as a comma-separated
list of integers. Duplicate numbers collapse. Laps are sorted by number and samples
within each lap by capture sequence. Optional channels come from the same rows.

A request can name up to eight distinct laps. Each lap can contain up to 36,000
samples. There is no separate total sample limit. Invalid lists, unknown channels
and exceeded limits return 400. A missing session or any laps without telemetry
return 404. For an existing session, the error lists every missing lap.

---

## Raw Telemetry Philosophy

Store **all raw telemetry**.

Reasons:

- Storage is inexpensive.
- New algorithms may need old data.
- Machine learning benefits from large datasets.
- Historical comparisons become possible.
- Bugs in algorithms can be fixed by replaying history.

---

## Backend feature folders

Each backend use case owns a folder under its project's `Features/`. An HTTP or WebSocket
feature registers its route and keeps the handler, request parsing, feature-specific responses
and mapping together. The host calls one registration method for the service.

| Project | Registration | Features |
| --- | --- | --- |
| Ingest.Api | MapIngestFeatures | CreateSession, UpdateSession, RecordLap, UploadTelemetryBatch |
| Read.Api | MapReadFeatures | ListSessions, GetSession, ListLaps, ListSampledLaps, GetLapTelemetry |
| Identity.Api | MapIdentityFeatures | ListPeople, GetPerson, CreatePerson, CreateAlias, DeleteAlias, ListAliases |
| Web | MapLiveFeatures | PublishTelemetry, WatchSession, ListRooms |
| Analysis | Library | EstimateLapTimeTrend |

To add a route, create `Features/<UseCase>/<UseCase>Endpoint.cs` and call its mapping method
from the service registration. Use the existing route group to inherit its prefix and access
policy. The live hub applies the publisher key check and viewer policies at their respective
entry points. Keep code used by multiple features in `Shared/` within that service, including
the live room registry and common response types. Features do not import sibling features.
Cross-process contracts stay in the contracts projects. Shared analysis outputs belong in
`Core.Analysis` so Strategy can consume `LapTimeTrend` without referencing the model.

Endpoints reach session and lap storage through the interfaces in `Core.Storage`: `ISessionReader`,
`ISessionWriter` and `ILapWriter`. They take and return plain records, so no endpoint sees an EF
entity or context, and each host registers the implementations. `ISessionWriter` stores a session
and its driver, car and track in one transaction. RaceRoom's `ILapWriter` upserts collector fields
in one statement and preserves any quality score the analysis engine assigned. `ITelemetryReader`
is still in `Persistence.Core`; `GetLapTelemetry` counts and fetches samples in one read snapshot.

`ListSessions` sorts by start time and session id, both descending. When a page includes
`nextBefore` and `nextBeforeId`, send them together as `before` and `beforeId` for the next page.
A timestamp alone still filters to sessions strictly older than that time. The final page omits
both cursor fields.

Mirror the feature path in the test project. Integration tests spanning multiple routes stay in
`Integration/`. Identity HTTP tests live under `RaceIntelligence.Ingest.Api.Tests/Features/Identity/`
to share one Aspire application with ingest. The identity database tests remain in
`RaceIntelligence.Identity.Tests`. The `RaceIntelligence.Architecture.Tests` suite checks route
placement, registrations, feature namespaces, imports, matching test folders and project references in CI.

## Collector Design

The collector reads the simulator and dispatches what it reads. Everything that *sends* data
anywhere is a **plugin**:

```
   Simulator ──▶ Connector ──▶ Collect loop ──┬──▶ Ingest plugin ──▶ Ingest API ──▶ PostgreSQL
                (ITelemetrySource)            │     buffered, ordered, retried
                                              │
                                              └──▶ Live plugin ────▶ Live hub ──▶ Dashboard
                                                    conflating, newest-wins
```

Responsibilities of the collector itself:

- Read simulator telemetry.
- Convert to canonical model.
- Dispatch to whichever plugins consume each event.
- Keep those plugins from being able to affect each other.

The collector should perform **no analysis**, and should not know where anything ends up. Adding a
destination costs a plugin, not a change to the collect loop.

### Why plugins share a lifecycle, not a sink interface

There is deliberately no uniform `ITelemetrySink`. The two paths have opposite definitions of
correct behaviour:

| | Archive | Live |
|---|---|---|
| Under pressure | Queues in capture order, logs drops if full | Drops the older frame |
| A lost message | Data gone forever | Correct — a newer one exists |
| After an outage | Resumes and uploads the backlog | Resumes with the current race |

One interface spanning both would force one path to adopt the other's failure mode: either the live
path starts buffering stale frames, or the archive path starts dropping telemetry. Plugins therefore
share only a lifecycle, and implement whichever of the four observer interfaces they consume —
sessions, samples, standings, slow channels — each bringing its own delivery semantics.

The ingest observer enqueues session registration, samples, operating ranges, laps and session
endings in capture order. One background worker handles HTTP requests. It holds each write
until it succeeds or fails permanently, retrying transient failures with delays from one to
thirty seconds. A repeatable HTTP 500 can be specific to one payload, so the worker allows
five additional retries for that status after the HTTP client's own retry policy. An open
circuit or connection failure does not consume that budget. Exhausting it or receiving a
permanent rejection skips the affected write. A failed registration then skips the entire session.

The default `DropWrite` mode keeps the live view responsive. Once the in-memory queue fills,
the collector counts and logs dropped samples. It reserves 64 additional entries for session
and lap events. Operators can select `Wait` to pause simulator polling when full. Process
failure, permanent rejections or a shutdown that exceeds the drain deadline can lose data.

### Composition is config-driven, not dynamic

The set of plugins the collector *can* run is fixed when it is built; configuration chooses which of
them actually run. That keeps the build trimmable and AOT-safe, avoids a public plugin API to keep
compatible across versions, and makes a misconfigured plugin a startup failure rather than a
load-time surprise mid-race. A genuinely new destination needs a rebuild — which, for a platform
deployed by the person developing it, is not a cost.

---

## Analysis Engine

Runs after races or on demand.

Responsibilities:

- Fuel usage
- Tire degradation
- Driver consistency
- Track evolution
- Traffic detection
- Pit stop simulation
- Undercut analysis
- Overcut analysis
- Stint analysis

Outputs are stored separately from the raw telemetry.

---

## Quality Scoring

Not every lap should influence the models equally.

Examples of low-quality laps:

- Heavy traffic
- Yellow flags
- Lockups
- Spins
- Off-track excursions
- Damage

Instead of deleting data:

Store observations.

Calculate quality later.

This allows better quality algorithms to be introduced in the future.

---

## Strategy Engine

Consumes analysis results.

Produces:

- Pit recommendations
- Fuel recommendations
- Tire recommendations
- Undercut opportunities
- Overcut opportunities
- Expected race outcome

Example:

```
Pit now

Expected gain:
+2.4 s
```

---

## Algorithm Versioning

Every strategy algorithm should have a version.

Example:

```
Tyre Model v1
Tyre Model v2
Tyre Model v3
```

Results should include the version that produced them.

Benefits:

- Compare algorithms.
- Roll back poor versions.
- Benchmark improvements.
- Measure prediction accuracy.

---

## Machine Learning Roadmap

Machine Learning is **not** required initially. The first implementations should be deterministic
algorithms, for example:

- Linear regression
- Tire degradation curves
- Fuel calculations
- Pit stop simulations

Once sufficient historical data exists:

Machine Learning can be introduced.

Possible models:

- Tire degradation prediction
- Pit window prediction
- Opponent strategy prediction
- Driver consistency prediction
- Fuel consumption prediction
- Setup recommendation

The models are trained using historical telemetry.

The raw database remains unchanged.

New models can always be retrained using the complete history.

---

## AI Race Engineer

The AI should **not** calculate telemetry.

Instead it explains the outputs.

Example:

> "Stay out for two more laps. Tire degradation is still acceptable, and pitting now would rejoin behind slower traffic. Waiting until lap 18 is estimated to gain 1.8 seconds."

This keeps AI focused on reasoning and communication rather than numerical calculations.

---

## Development Roadmap

Deliberately unnumbered. Earlier drafts of this document and the README used phase numbers that
disagreed with each other, and the ordering below is a preference rather than a schedule — analysis
work can start before multi-simulator support is finished, and probably will.

### Built

- RaceRoom connector
- Canonical telemetry model
- PostgreSQL storage
- Background upload and session storage

### In progress — the platform

- Collector plugin host: the collect loop dispatches, plugins deliver *(built)*
- Per-sim storage: the schema no longer scopes anything by game, each ingest API serves exactly one
  simulator *(built — [0001](decisions/0001-per-sim-storage.md) steps 1–3)*
- Per-sim **wires**, typed end to end: every RaceRoom channel is a `[Key(n)]` member on the ingest
  and live wires and a typed column in the database, generated from one manifest. 68% of the
  telemetry table used to be JSON *(built — [0001 "The wire, reconsidered"](decisions/0001-per-sim-storage.md))*
- The translator layer that restores cross-sim comparison *(designed —
  [0002](decisions/0002-cross-sim-translator.md); its identity registry is built, the translator
  itself is not)*
- The cross-simulator identity registry, which had to exist **before** the second simulator's
  database rather than after it *(built — `person` and `person_sim_alias` in their own database,
  with a small service for the hand-curation; [0002 §1](decisions/0002-cross-sim-translator.md))*

### In progress — the live dashboard

- Whole-field standings from the connector, and the live wire contracts *(built)*
- Collector live publishing, independently switchable from archiving *(built)*
- Server-side lap history, so a race engineer sees a whole stint rather than the last lap *(built)*
- A low-rate channel for slow-moving values such as car damage, typed rather than a JSON document
  *(built)*
- Live hub: publisher and viewer sockets, room registry, timing tower *(built)*
- Dashboard: TanStack Start on its own origin, the room in the URL, timing tower with expandable
  per-lap rows *(built)*
- The pit wall: one page the engineer arranges, out of a capability-gated widget catalogue, saved
  per simulator and exportable as a file *(built)*
- Three rate classes on the wire — the focus frame, a stint frame, and a slow frame — each typed and
  carrying what changes at its rate *(built)*
- Charts whose channels can be toggled per tile, so one widget can be narrowed to a single corner
  *(built)*
- Merging several collectors in one session into one enriched view
- Comparing several cars at once: the wall draws the selected car today, and the widgets are keyed
  by driver so the overlay is additive. Needs the hub's focus cap raised and, at that point,
  probably a viewer that asks for only the channels its wall shows
- A historical read API, which is what the second half of the telemetry chart backlog waits on —
  every scatter, histogram and cross-session view needs stored telemetry rather than a rolling
  window
- RaceRoom cut-track warnings and tyre subtype, typed on the wire and in RaceRoom storage
  columns *(built)*
- RaceRoom-specific channels not yet on the live wire: pit menu state

### In progress — analysis

- Lap-time trend over a stint
- Fuel model
- Lap quality detection
- Driver consistency
- Traffic detection

### Planned — strategy

Once analysis produces enough per-stint numbers to reason over:

- Pit simulator
- Tyre strategy
- Undercut and overcut prediction
- Race simulations

### Planned — machine learning

Once enough history exists to train on:

- Historical training
- Model comparison
- Prediction accuracy
- Continuous retraining

### Planned — AI race engineer

Explaining the strategy engine's output in plain language, as described above. It depends on the
strategy engine existing, so it comes after it — not because of a fixed slot in a sequence.

### Ongoing — more simulators

Connectors for Assetto Corsa Competizione, iRacing, Automobilista 2, Le Mans Ultimate, rFactor 2 and
whatever comes next. A new simulator costs a connector and a storage image; the collector, the wire
and the live hub are unchanged, so this can happen at any point rather than waiting its turn.

---

## Decision records

Design decisions that changed something written above, kept as their own records rather than folded
in silently:

| | |
|---|---|
| [0001](decisions/0001-per-sim-storage.md) | Storage becomes one database per simulator |
| [0002](decisions/0002-cross-sim-translator.md) | The translator that restores cross-simulator comparison |

---

## Guiding Principles

1. **Collect first, analyse later.**
2. **Raw telemetry is immutable.**
3. **The per-simulator databases are the single source of truth.** Everything cross-simulator is
   derived from them and can be rebuilt.
4. **Algorithms are replaceable and versioned** — including the translator.
5. **Every session records the game version, telemetry API version and connector version that produced it.**
6. **Machine learning is an enhancement, not a requirement.**
7. **The collector, the wire and the live hub are simulator-agnostic.** Storage is deliberately not:
   it is shaped to the simulator it holds, and the translator is what puts the pieces back together.
8. **The AI explains decisions instead of making opaque calculations.**
9. **Design for extensibility without overengineering the first implementation.**
