# Decisions

These decisions shape the system and are hard to reverse. Each entry describes the choice, the reasons and the
alternatives. Update it when the decision changes.

Small rules for the code are in [Patterns](patterns.md).

## Raw telemetry is permanent

**We never change or delete stored telemetry.** We can apply new algorithms to past races and rerun corrected ones. Each
recording has the versions of the telemetry API, the connector and, when known, the game, because an update can change
what a value means.

## One database per simulator

**Every simulator has its own database, ingest API, read API and upload format.** Simulators report different data, so a
common format would force connectors to invent missing values.

Each channel has a typed column.

- **The cost:** each simulator needs extra services. Queries can't span simulators. Comparisons require the
  [translator](roadmap.md#comparing-simulators).
- **Rejected:** one database with a game id per row and a JSON column for game-specific data.

## Shared code contains only what it reads

**Each game owns its telemetry, its storage and the charts that need its channels.** Shared code handles sessions, laps,
timing and their charts. Of a sample it reads only the recording id, sequence number and time. It passes game data as a
type parameter or opaque JSON.

| Shared | Owned by each game |
|---|---|
| Ids, times, track, car and driver names | All telemetry channels, including speed and tyres |
| A lap's number, time and validity | Anything else about a lap, such as the fuel used |
| The timing, with yellow sectors and the time left | Damage, other flags, temperature ranges |
| Live hub, identity service, PostgreSQL server | Ingest, read and replay services, database, dashboard |

**A game also owns its storage code:** entities, tables, migrations and queries. Shared endpoints use the interfaces in
`Core.Storage`. Once we support a second simulator, we can move common code to a shared project.

- **Rejected:** a shared type that lists every game's samples. Every new game would change all of the shared code.
- **Rejected:** sharing storage code with only one game. The design would reflect RaceRoom alone.

## Channels are declared once

**`channels/raceroom-telemetry.channels` is the only list of RaceRoom's channels.** The generator produces the message,
entity, mapping, bulk writer and API channel list. The bulk upload matches values to columns by position, so
inconsistent ordering could silently store camber as ride height.

## Recording and live view are separate paths

**The plugins use separate sending interfaces.** Recording can wait but should lose nothing. The live view can lose
messages but must be prompt. One interface would impose the same failure mode on both.

**The plugins are chosen when the collector is built.** The live view is always on, and recording can be turned off.
Loading plugins at run time would require a stable public API and risk mid-race errors.

**Uploads use HTTP, and the live view a WebSocket.** Batches and live messages from the collector are MessagePack.
Recordings and laps are JSON. We rejected gRPC because both ends already share C# types, browsers lack native support
and proxy support varies.

## Sessions and recordings

**A session is what happened on the game server. A recording is what one driver's collector sent about it.** Two friends
in one race have one session with two recordings.

| Belongs to the session | Belongs to the recording |
|---|---|
| Track, kind of session, rules | Versions of the game and the connector |
| Timing and laps of every car | Telemetry and temperature ranges |

- **The server matches recordings** by comparing when each car completed its laps. This works even with delayed uploads
  and inaccurate clocks. Nobody enters a code.
- **The server keeps uncertain matches separate.** The two drivers must have seen each other, and at least three
  completed laps across the field, and more than half of the shared ones, must match. Sessions can merge later, but a
  merge is irreversible.
- **The collector only knows the id of its recording**, because it sends telemetry before the server has answered.
- **Only the person who started a recording can add to it.** Nobody owns a session.
- **A session has the id of its earliest recording.** Old URLs resolve to the merged session.
- **Rejected:** letting the collectors agree on a session. An upload would have to wait for them.

## Everybody has an id

**Every car in a session has a driver, known by the simulator's id and never by name.** Players change their names, and
two can have the same one.

- **Computer drivers have no id**, so each collector generates the same id from the driver's name and livery.
- **A car that nobody can identify is left out.** Nothing is recorded or shown live until the id of the local player is
  known.
- **Even old sessions show the latest name.**
- **The read API returns simulator ids only for drivers who recorded the session.** Others get internal ids.
- **The cost:** the database has the ids and names of people who don't use the platform.

## People and keys have their own database

**The identity service manages people, their keys and their simulator accounts.** Its database must outlast any
simulator database. People link accounts manually because names change and the same id can identify different drivers
across simulators.

## One address, with a gateway in front

**Only the gateway (Caddy) is public. It routes requests by path.**

| Path | Service |
|---|---|
| `/` | The landing page |
| `/sims` | The list of simulators, from `identity` |
| `/admin/` | `identity` |
| `/live/` | `hub` |
| `/raceroom/` | `raceroom-dashboard` |
| `/raceroom/api/` | `raceroom-read` |
| `/raceroom/ingest/api/` | `raceroom-ingest` |

- **Services need no public URL setting.** A page uses the address it was loaded from. The hub accepts a page whose
  `Origin` is the address of the request.
- **The gateway has two ports.** Port 8080 serves the home network. Port 8081 trusts the tunnel's `CF-Connecting-IP`
  header. Never publish it, as anyone with access could spoof a client IP.
- **The gateway rejects ambiguous paths** such as `..`, encoded slashes and `/ADMIN`. Different interpretations by the
  tunnel, gateway and service could expose restricted routes.
- **The cost:** the admin portal and the dashboards share an origin, so a script in a dashboard could act as an
  administrator. The dashboards therefore only run their own scripts, and the gateway removes the login cookie for
  everything but `/admin/`.
- **Rejected:** one address per service. A single wrong address could stop a page connecting to another service.

## Ingest and read are separate services

**Ingest accepts keys and writes. Read has no keys and only reads.** They use separate logins for the same database. The
hub has no database login.

## Several hubs, one keeper

**Several hubs run at the same time, and one is the keeper of the rooms.** When a hub stops, pages and collectors
connect to another and the race goes on.

- **Redis connects the hubs.** It relays messages, identifies the keeper and saves rooms once a second. If Redis goes
  down, the live view freezes. Recording is independent of Redis.
- **A hub can run alone without Redis** for development and tests.
- **The cost:** one keeper handles all races, so adding hubs supports more viewers but no more drivers. All hubs must
  run the same build.
- **Rejected:** queuing messages because old timing is useless, and letting hubs assign rooms independently because they
  could disagree.

## The server builds its own images

**There is no registry yet.** Nothing is released, and every process must come from the same commit.

**A one-off container creates the tables** before the services start. They need no permission to alter tables, and
failures appear in one place.
