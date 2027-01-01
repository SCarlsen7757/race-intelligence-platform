# Architecture

How the system works today. The reasons are in [Decisions](decisions.md).

## The parts

```
Gaming PC, per game      Server, per game                         Server, shared

Simulator
   │
Connector
   │
Collector ── upload ───► Ingest API ───► the game's database      PostgreSQL server
   │                     Read API   ◄─── the game's database      Identity service and admin portal
   │                        │
   │                     Dashboard  ◄──────────────────────────── Live hub
   │                                                                 ▲
   └──────── live view ──────────────────────────────────────────────┘
```

Every game has its own collector, services, database and dashboard. The shared parts never read a game's telemetry. A
gateway provides a single address.

| Part | Project |
|---|---|
| Connector: converts game data into events | `Connectors.RaceRoom` |
| Collector: gives every event to its plugins | `Collector`, `Collector.Abstractions`, `Collector.Plugins.*`, and `Collector.RaceRoom`, which is the program |
| Inter-process messages | `Ingest.Contracts`, `Live.Contracts`, `Live.RaceRoom`, `RaceRoom.Telemetry` |
| Ingest API | `Ingest.Api` defines endpoints. `Ingest.RaceRoom` hosts them |
| Read API | `Read.Api` defines endpoints. `Read.RaceRoom` hosts them |
| Live hub | `Web` |
| Replay: shows a stored session on the live screens | `Replay.RaceRoom` |
| Identity service and admin portal | `Identity`, `Identity.Api`, `Identity.Client` |
| Storage | `Core` defines interfaces, `Persistence.RaceRoom` tables and queries |
| Dashboards | `web/apps/`, with `web/packages/shared` |
| Local development | `AppHost`, `ServiceDefaults` |

The projects are in `src/`, and their names begin with `RaceIntelligence.`.

## The collector

The connector emits a single stream of events for session starts, samples, timing updates, laps and session ends. The
collector passes each event to its plugins in order, without analysing the data or knowing its destination.

| | Ingest plugin | Live plugin |
|---|---|---|
| Job | Store everything | Show what is happening now |
| When it can't keep up | Queues in order | Replaces the older message |
| After an outage | Uploads what it has queued | Resumes live |

The plugins don't affect each other. [Collector](collector.md) covers when collectors record and what they send.

### Uploading

One worker uploads queued items in order and retries if the server is unreachable. Resending an item never creates a
duplicate.

- The queue reserves 64 slots for sessions and laps. If an outage fills it, the plugin drops, counts and logs new
  samples.
- The worker logs and skips permanently rejected uploads. If registration fails permanently, it skips the session. It
  treats HTTP 500 as permanent after five retries.
- The worker sends the timing of all cars after the driver's samples. After one permanent rejection or three failures in
  a row it skips timing for the rest of the session.
- A crash or shutdown lasting over ten seconds discards the remaining items in the in-memory queue.

## The live view

```
collector ── 60 Hz: what changes fast, such as pedals and speed
          ── 10 Hz: the timing of every car                          ──► hub ──► browser
          ──  1 Hz: everything else about the car
```

A new message replaces an unsent one of the same kind, so a slow connection gets fewer messages and not old ones. The
collector and hub send slow frames last to avoid delaying the traces.

The hub reads the timing, and passes on the car's data without reading it. Telemetry comes only from drivers who run a
collector. Timing and lap history cover every car.

### Rooms

A live session is a **room**. Each collector starts in its own room because the game may not identify the server. At
most once a second the hub compares rooms with the same track and session type. It merges them if the drivers can see
each other and the positions and the time remaining fit. If in doubt, it keeps them separate.

- **Timing comes from one collector at a time** to keep each snapshot consistent. Car-specific data comes from that
  car's collector.
- **The hub counts laps from timing data** and keeps up to 512 per driver until the room closes.
- **Each room has its own clock** based on game time. It stops during pauses and continues when another collector takes
  over.
- **A room closes** after 30 seconds without a collector. The page then links to the stored session, if there is one.

### Several hubs

Any number of hubs can run. One acts as the **keeper**, assigning collectors to rooms and counting laps. The others
serve viewers from local copies. The hubs communicate via Redis, which stores room state so another hub can take over.

Anyone with the address can watch. Publishing requires a key because viewers can't spot fake timing.

## Stored sessions

A **recording** is what one driver's collector sent. A **session** is what happened on the game server, and can have
several recordings. The ingest API automatically groups related recordings. See the [data model](data-model.md).

The read API has no keys or write access. The dashboard loads samples and calculates results in the browser, including
where drivers lost time.

## Access

| Who | Credentials |
|---|---|
| A viewer | None. The dashboards are open |
| A collector | The driver's key, from the admin portal |
| An administrator | A login |
| A service asking about a key | The service key |

- **Revoking a key** takes effect within a minute while the identity service is running, and closes an open live
  connection.
- **When the identity service is down**, each service keeps accepting the keys it has already checked. Other collectors
  are told to try again.
- **Each database has its own logins.** The reader can't write. The writer can't alter tables or delete telemetry.
