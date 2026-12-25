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
Gaming PC, per game        Server, per game                     Server, shared
-------------------        ----------------                     --------------

Simulator
   | shared memory or UDP
Connector
   |
Collector --- upload ----> Ingest API ---> own database         PostgreSQL server
   |                       Read API  <--- own database          Identity service and admin portal
   |                          |
   |                       Dashboard <------------------------- Live hub
   |                                                                ^
   +--- live view --------------------------------------------------+
```

Each game has its own column of services. What they share never looks inside a game's telemetry. The
rule for what goes where, and why, is in
[ADR 0004](decisions/0004-shared-code-and-per-game-services.md).

Analysis, strategy, machine learning and the AI engineer build on the stored data. Only the first has
been started.

### The live path

The upload is the archive path: permanent, batched, and read long after the session. The live view is a
second path with the opposite priorities, feeding a dashboard a race engineer watches while the race
happens.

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

The collector publishes the car at three rates, and the simulator decides what goes in each. The tower
runs at a tenth of the fastest rate because positions and gaps do not change between two 60 Hz frames.
Slow values, such as damage and flags for RaceRoom, move on the scale of a race. In both the collector's outbox and each viewer's queue, the slow
frame sits at the *bottom* of the priority ladder: a once-a-second message must never interrupt the
traces a race engineer is reading.

The hub passes a car's values on as the JSON document the simulator's connector wrote, and never reads
them. A value the simulator does not report is absent rather than a made-up number.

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

**Who is in the same room is worked out from what they see.** A game may not say which server it is on, and
two servers can be on the same track. So every collector gets a room of its own, and once a second the hub
compares the rooms on the same track (`SessionMatcher`). Two become one when each driver is among the
other's cars, those cars are in the same places and the same time is left. When it isn't certain they stay
apart, because a wrong match would mix two races. Viewers of the room that goes are sent to the one that
stays, with the driver they had chosen, and its old address leads there too. The hub's log says what it saw
of every two collectors.

**A room has its own clock**, and laps and gaps are timed by it. Each game counts from its own start, so
the hub adds up the time that passes in the game it takes the timing from, and carries on from there when
another collector takes over. That is right over an uneven connection, while a game is paused and in a
fast replay, none of which the hub's own time is. Whether a screen is out of date is still a matter of
real time.

---

## Core Design Principles

### Every simulator owns its telemetry

There is no telemetry format that all simulators are translated into. Simulators do not report the
same things, not even speed or tyres, and a common format would force a connector to invent what its
simulator lacks.

Shared code knows a sample's session, sequence number and timestamp, and nothing else. It also knows
the facts every session has: the track, the car, the drivers, the laps and their times, and the
standings.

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

Shared code never lists these. A channel is declared once, in the simulator's own manifest
(`channels/raceroom-telemetry.channels`), and the wire type, table and read allowlist are generated
from it. See [ADR 0001](decisions/0001-per-sim-storage.md).

What a simulator says about a session or a lap beyond the common fields travels as a `Details` JSON
document. Shared code passes it along unread, and the simulator's own storage decides which values
get a column.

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
- The **names** — each driver has a row in `driver_names` for every name they have had,
  with when it was first and last seen. Every session shows the newest, also those from before
  the change. That is the one from the latest session, not from the latest upload.

A sim driver id used to be scoped by game, because ids are only unique within the simulator that
issued them and a RaceRoom user id would otherwise collide with a future iRacing customer id. That
scope is gone: the database is one simulator now, so there is nothing in it to collide with
([0001](decisions/0001-per-sim-storage.md)). What the scope bought — one human recognisable across
simulators — moved to the identity registry, which is asserted by a person rather than derived from
an id ([0002](decisions/0002-cross-sim-translator.md), built).

Everybody in a race is stored this way, not only who sends data
([0006](decisions/0006-everybody-has-an-id.md)). RaceRoom's id is in the database and in the live view. The read API
gives out an id of its own.

Not every car has an id: computer drivers and offline sessions don't. Those are known by their name in the
session. When a recording without an id is read, it is shown as that of the only driver whom the same uploader has
recorded with that name. That is a guess, so it isn't stored.

---

### Sessions and recordings

```
Session     track, type, first or second of its type, start, fuel usage rate, tyre wear rate
Recording   the session, its car there, game version, uploader, start, end
```

A **session** is what everybody on the game server has in common. A **recording** is what one driver's
collector sends about it. Telemetry belongs to a recording, and the timing and the laps of all cars to the
session. The collector gives out the id of the recording, and only its uploader can add to it.

Everybody who drives together ends up in one session. The ingest API finds out by itself, from when each car
crossed the line (`SessionJoin`), and so also learns how far the clocks of the drivers' computers are apart. How
that works and what it can't do is in [0005](decisions/0005-sessions-and-recordings.md).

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

**The driver** follows from the car in the session. The car keeps the name it had then, because that is what two
recordings of one session have in common when an id is missing.

---

### Laps

```
Entry, lap number   whose lap it is
Lap time, valid
Sector times        cumulative, so the last is the whole lap
Position, crossed   at the end of it
Recording           whose telemetry has it, if anybody's
Quality score
```

One row for each lap of **every** car, whoever recorded it. The collector works the laps out from the timing, which
it sees more often than it stores it, and sends each once. A driver's own collector also reports their own laps, and
it decides about the time and whether the lap was valid. When several drivers record, the earliest recording decides
about the rest, and the others fill in what it does not know.

A simulator adds columns of its own. RaceRoom's is the fuel used, which is only known of drivers who record.

---

### Timing of every car

```
Entry      who drives which car, their place on the grid and at the end, how they finished
Pit visit  the lap in, the lap out, the time in the pit lane, whether the car stood still
Snapshot   the time, the time left, the race length, the pit window, the yellow sectors
Car        its place, laps, place on the lap, the time on this lap, gaps, pits and penalties
```

Snapshots are taken about twice a second of the game's own time, for the whole field. They are what the live view
shows, so a stored race can be shown again. An hour with 30 cars is 216,000 rows, so a snapshot does not repeat
what only changes once a lap: the last and the best lap are found among the laps. When several drivers record,
each moment is still stored once.

An entry has a number that means nothing outside its session, and the driver if their id is known. The driver can't be
the key: computer drivers have none, and somebody who begins again from zero is there twice. A recording says which entry its driver is, and
`recording_entries` which one is meant by each number that its collector uses.

`GET /api/v1/sessions` lists the sessions, newest first, each with everybody who recorded it.
`GET /api/v1/sessions/{id}` is one of them, also by the id of one of its recordings.

`GET /api/v1/sessions/{id}/timing` returns how it went for each car: its place on the grid and at the
end, its laps with sector times and the place at the end of each, and its visits to the pits.
It is an empty list for a session without timing. The end of a lap is given in the time of the game, which stands
still in a pause, or in that of the session when several drivers recorded it. Then nobody could pause.

---

### Telemetry

High-frequency telemetry samples, with one typed column per channel the simulator reports. This is the
largest table, and it is different for every simulator.

#### Reading stored laps

`GET /api/v1/recordings/{id}/telemetry?lap=1,3&channels=camberFl` returns the recording ID
and a `laps` array, even for one lap. Supply `lap` exactly once as a comma-separated
list of integers. Duplicate numbers collapse. Laps are sorted by number.

Each lap has a `sampleCount` and one list per channel under `channels`, in capture order and all of
that length. A missing value is `null` in its place. A channel the simulator never reported on that
lap is left out.

A request can name up to eight distinct laps. Each lap can contain up to 36,000
samples. There is no separate total sample limit. Invalid lists, unknown channels
and exceeded limits return 400. A missing recording or any laps without telemetry
return 404. For an existing recording, the error lists every missing lap.

#### Reading a whole session

`GET /api/v1/recordings/{id}/telemetry/trend?channels=fuelLeft&highest=brakeTempFl` reads a session from
its first lap to its last, for how something changes over the laps. The database splits it into about
2,000 steps of the same number of samples, so an hour is no larger an answer than ten minutes. `channels`
are read from one sample of each step. `highest` is for what comes and goes between them, and has the
highest of all the samples in the step. The answer has `lapNumbers`, one for each step, and a list of the
same length for each channel.

Stints are not stored. Whoever reads the laps finds them where tyres are new or there is more fuel, so
sessions recorded before anybody thought of it have them too.

`GET /api/v1/recordings/{id}/operating-windows` is RaceRoom's own, from its read service. It has the
temperatures that each tyre and brake works best in, for every compound that was used.

`GET /api/v1/recordings/{id}/map-lap` is also RaceRoom's own. It says which lap to draw the circuit from:
a valid one of the recording itself, or of another one on the same layout. The answer has no `lap` when
nobody has been recorded there with positions. The lap itself is then read like any other.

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
| Ingest.Api | MapIngestFeatures | CreateSession, UpdateSession, RecordLap, UploadTelemetryBatch, UploadTimingBatch |
| Read.Api | MapReadFeatures | ListSessions, GetSession, ListLaps, ListSampledLaps, GetLapTelemetry, GetSessionTrend, GetTiming |
| Read.RaceRoom | MapRaceRoomReadFeatures | ListOperatingWindows |
| Identity.Api | MapIdentityFeatures | GetAccount, CreateFirstAdmin, SignIn, SignOut, ListSims, ListPeople, GetPerson, CreatePerson, UpdatePerson, CreateAlias, DeleteAlias, SetUploadPermission, IssueKey, RevokeKey, ResolveKey |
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
in one statement and preserves any quality score the analysis engine assigned.

Telemetry goes through `ITelemetryWriter<TSample>` and `ITelemetryReader`. Shared code knows only a
sample's session, sequence number and timestamp. Every channel belongs to its simulator, and so does
whatever a session or lap carries beyond the common fields: that travels as a `Details` document
which shared code passes along unread. `ITelemetryReader` counts and fetches a lap's samples in one
read snapshot, and returns the channels the caller named.

`ListSessions` sorts by start time and session id, both descending. When a page includes
`nextBefore` and `nextBeforeId`, send them together as `before` and `beforeId` for the next page.
A timestamp alone still filters to sessions strictly older than that time. The final page omits
both cursor fields.

Mirror the feature path in the test project. Integration tests spanning multiple routes stay in
`Integration/`. The identity service's tests, HTTP and database, are in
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
- Turn it into that simulator's own typed sample.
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
share only a lifecycle, and implement whichever of the observer interfaces they consume, each bringing
its own delivery semantics.

The ingest observer enqueues session registration, samples, operating ranges, timing, laps and session
endings in capture order. One background worker handles HTTP requests. It holds each write
until it succeeds or fails permanently, retrying transient failures with delays from one to
thirty seconds. A repeatable HTTP 500 can be specific to one payload, so the worker allows
five additional retries for that status after the HTTP client's own retry policy. An open
circuit or connection failure does not consume that budget. Exhausting it or receiving a
permanent rejection skips the affected write. A failed registration then skips the entire session.

The timing of the other cars must not cost the driver's own samples. It is sent after them, and when the
server cannot store it, it is kept and sent again after the next ones. Finished laps travel with it, and one that
finds the queue full goes with the next. After three failures in a row it is
left out for the rest of the session.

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
- Telemetry channels declared once per simulator
- Admin portal with a collector key per driver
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
- Tabs of charts that the engineer arranges, out of a catalogue of ready-made ones *(built; sharing
  them as a file is not)*
- Three rate classes on the wire — fast, medium and slow — in one car frame whose payload belongs to
  the simulator, so the hub never needs to know what a car reports *(built)*
- Merging several collectors in one session into one enriched view
- Comparing the telemetry of several cars at once: the charts are about the selected driver today.
  Needs the hub's focus cap raised and, at that point, probably a viewer that asks for only the
  channels its charts show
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
