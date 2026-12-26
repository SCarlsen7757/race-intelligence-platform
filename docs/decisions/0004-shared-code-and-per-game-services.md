# 0004 — What is shared between games, and what each game owns

**Status:** Accepted and built.
**Changed later by:** [0005](0005-sessions-and-recordings.md). A recording has an owner and a session does not, and the
writer may delete the rows that joining two sessions replaces. [0008](0008-a-game-owns-its-storage-code.md) moves all
storage code into the game's project.
**Builds on:** [0001 — per-simulator storage](0001-per-sim-storage.md) and
[0003 — deployment topology](0003-deployment-topology.md). Where 0003 says that the dashboard is
shared, or that collector keys are configured on the server, this decision replaces it.

## Context

RaceRoom's types had ended up in code meant for every game: the collector, the contracts, the hub and
the dashboard. Speed, engine speed, pedals and tyres were required fields there. A game without one of
them would have had to invent a value.

There is one game today, and no second one planned soon. The aim is that adding one is safe, not to
build for it in advance.

## Decision

**Shared code only contains what shared code itself reads.**

| Shared | Owned by each game |
|---|---|
| A session's ids, times, track, car and driver names | Every telemetry channel, speed and tyres included |
| A lap's number, time and validity | Anything else about a lap, such as fuel used |
| The standings, which the hub sorts and merges, with the sectors under yellow and the time left | Damage, all other flags, temperature ranges |
| A sample's session, sequence number and timestamp | Live messages, tables, analysis and dashboard panels |

Shared code carries a game's own data in one of two ways, and reads neither:

- **A type parameter**, for telemetry on its way to storage. `ITelemetryWriter<TSample>` is fully typed
  in RaceRoom's projects and knows no channel in shared ones.
- **A JSON document**, for a session's or lap's `Details` and for live car frames.

A shared type or union that lists every game's samples was rejected. Shared code would then have to
know every game, and adding one would mean changing and rebuilding all of it.

An architecture test enforces this: only projects with a game in their name, and AppHost, may
reference that game's projects, directly or through another one.

**Storage sits behind interfaces, and the rest of the code has no such layers.** `Core.Storage`
declares what the endpoints need, and Entity Framework stays in the persistence projects. This is the
part of hexagonal architecture that pays for itself here. Strategy, ML and AI are still empty, so
layers around them would protect nothing.

**One server runs one set of shared services, plus one set per game.**

| One per server | One per game |
|---|---|
| PostgreSQL | Database |
| Live hub | Ingest API, read API, replay service and migrations |
| Identity service with the admin portal | Dashboard |

`compose.yml` holds the first column. Each game adds a file, such as `compose.raceroom.yml`, and that
file also tells the shared services about the game.

The games share a PostgreSQL server but never a database. A driver's or car's id is only unique within
its own game, so a shared database would mix them up.

**Each database has its own logins.** The owner runs the migrations. The writer, used by the ingest
API, cannot delete rows or change tables. The reader, used by the public read API, cannot write. None
of them can open another game's database. `deploy/create-database.sh` creates them.

**A key belongs to a driver, not to a server setting.** Admins issue and revoke keys in the portal. The
ingest API and the hub ask the identity service about a key and remember the answer briefly. If that
service is down, known keys keep working, because losing a race's data is worse than a revoked key
working a little longer. The first driver to upload a session owns it, and nobody else can add to it.

## Consequences

- Another game costs a connector, a channel manifest, storage, three small hosts, a dashboard app and
  a compose file. Nothing shared has to change.
- Each game needs its own public addresses for its dashboard, read API and ingest API. The hub's is
  shared.
- Shared code cannot offer anything that needs a channel, such as a speed chart. A dashboard gets the
  shared chart parts and names its own channels.
- Live car frames are larger than they were, because JSON names each value. The size was measured and
  accepted.
- Until the first release, collectors and server have to be built from the same commit. Nothing
  detects an outdated collector yet.
