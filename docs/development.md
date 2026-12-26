# Running the platform in development

This describes running the platform on the **gaming PC** — the machine RaceRoom is installed on.
That's the only machine where the collector can do anything useful, because the RaceRoom connector
reads a Windows named shared-memory block that only exists while the game is running.

## Prerequisites

| | Needed for |
|---|---|
| .NET SDK 11.0.100 (see `global.json`) | everything |
| Windows | the RaceRoom connector — it is marked `[SupportedOSPlatform("windows")]` |
| RaceRoom, running | actual telemetry. The collector starts fine without it and waits |
| Docker Desktop | Options A and C below, and the full test suite. Not needed for Option B |
| Node 26 | the dashboard — its own service now, so also Option A, which launches it |

---

## Option A — the whole stack locally (Aspire)

Runs PostgreSQL, the ingest API, the identity registry and the collector together on this one
machine. Use this when you're developing the pipeline itself and want to see telemetry land in a
database.

```powershell
dotnet run --project src/RaceIntelligence.AppHost
```

The first run generates the passwords and keys, so there is nothing to set up. Aspire keeps them in a
file outside the repository. To see them:

```powershell
Get-Content ~/.aspire/secrets/0c7d49b7-54f9-428f-a25c-80816c22e7df/Development.json
```

The Aspire dashboard opens in a browser with every resource, the race-engineer dashboard among
them. The collector publishes live as well as archiving here — AppHost sets
`Collector__Live__Enabled`, unlike the shipped default — because the point of the full graph is to
exercise the whole pipeline.

AppHost also wires the two halves of the two-origin split, so neither needs configuring by hand: the
dashboard is given the hub's endpoint as `HUB_URL`, and the hub is given the dashboard's origin as
`Live__AllowedOrigins__0`. Node must be on `PATH`; Aspire runs `npm install` and `npm run dev` for
the dashboard resource.

The `admin` resource is the admin portal, where drivers and their collector keys are managed. The
first visit asks for a setup code, which is in the log of the `identity-api` resource. The collector
that AppHost starts already has a key, from a driver called "Development". If you forget the portal
password, this prints a new one while AppHost is running:

```powershell
$env:ConnectionStrings__identity = "Host=localhost;Port=55432;Database=identity;Username=postgres;Password=<postgres-password from the secrets file>"
dotnet run --project src/RaceIntelligence.Identity.Api -- reset-password <name>
```

The hub's own room list is readable at `<web>/api/v1/live/rooms` for a curl-level check.

PostgreSQL runs in a container with a persistent data volume named after its major version, so
telemetry survives restarts — deliberately, since losing a test session's data on every restart
would make the "raw data is permanent" behaviour impossible to exercise. It's also reachable on a
fixed host port (`55432`, chosen to avoid colliding with a locally installed Postgres on the default
`5432`) with the password from the secrets file, so an external tool's connection settings — host
`localhost`, port `55432`, user `postgres`, database `raceintel` — stay valid across restarts too. A
new major version gets a new, empty volume and leaves the old one alone, because PostgreSQL cannot
open another major version's data.

**Database migrations apply automatically here.** That only happens in Development
(`Program.cs`); production applies them out-of-band as an explicit step.

## Option B — collector only, against the home server

Once the ingest API and PostgreSQL live on the home server, this is the normal day-to-day mode on
the gaming PC. No Docker needed here.

```powershell
dotnet run --project src/RaceIntelligence.Collector.RaceRoom
```

Point it at the server by overriding two settings — environment variables are easiest:

```powershell
$env:Collector__Ingest__BaseUrl = "http://home-server:5443/"
$env:Collector__Ingest__ApiKey  = "<your key from the admin portal>"
dotnet run --project src/RaceIntelligence.Collector.RaceRoom
```

`Ingest:BaseUrl` **must end in a trailing slash** or the relative request paths won't combine
correctly with `HttpClient.BaseAddress`.

Those are the ports that Compose publishes on the network at home. From somewhere else it is the `https` address of the
tunnel, see [deployment.md](deployment.md).

To also publish a live view for a race engineer to watch, add the hub and pass `--live`:

```powershell
$env:Collector__Live__BaseUrl = "http://home-server:5044/"
$env:Collector__Live__ApiKey  = "<the same key>"
dotnet run --project src/RaceIntelligence.Collector.RaceRoom -- --live
```

## Option C — API and collector separately, no Aspire

Occasionally useful for debugging one service in isolation. Two things are missing without Aspire:
a database, and the connection string pointing at it.

Nothing in this repo starts a bare PostgreSQL for you, so use the one AppHost creates — start
AppHost once as in Option A and leave its container running, then stop the AppHost-launched API and
run it yourself. That container listens on `55432` with the password from the secrets file.

Without a connection string the API throws `Connection string 'raceintel' is not configured.` at
startup, so supply one:

```powershell
$env:ConnectionStrings__raceintel = "Host=localhost;Port=55432;Database=raceintel;Username=postgres;Password=<postgres-password from the secrets file>"

dotnet run --project src/RaceIntelligence.Ingest.RaceRoom --launch-profile https
```

The ingest API and the hub ask the identity service about every collector key, so run that too. The
three find each other through their `appsettings.Development.json`:

```powershell
$env:ConnectionStrings__identity = "Host=localhost;Port=55432;Database=identity;Username=postgres;Password=<postgres-password from the secrets file>"
dotnet run --project src/RaceIntelligence.Identity.Api
```

Any other PostgreSQL works too — adjust host, port and password to match it.

Then run the collector as in Option B with the key `dev-local-only-collector-key`, which the identity
service creates in Development. The base URL does not line up by itself. Under Aspire the collector resolves the API through
service discovery (`https+http://ingest-api/`, injected by AppHost), so no port is baked into
`appsettings.Development.json`. Running without Aspire there is nothing to resolve, so point the
collector at the API's `https` launch profile URL yourself — see
`src/RaceIntelligence.Ingest.RaceRoom/Properties/launchSettings.json` for the port:

```powershell
$env:Collector__Ingest__BaseUrl = "https://localhost:<https-port-from-launchSettings>/"
```

---

## What you should see

The connector runs a small state machine, and the console is where you observe it:

```
Disconnected  →  WaitingForSimulator  →  Connected  →  InSession
```

- **WaitingForSimulator** — trying to open the game's shared memory. Normal before you launch the game.
  The line says why when the game runs but its version is not one that the collector can read.
- **Connected** — shared memory opened and its layout accepted. The connector requires API major
  version 3 and refuses anything else rather than risk misreading every field. Within major 3 it
  checks the block's layout rather than its minor version — see
  [The RaceRoom shared-memory layout](#the-raceroom-shared-memory-layout) below.
- **InSession** — you left the menus into a recognized session type. Telemetry is flowing at 60 Hz.

A session ends when you change track, layout or session type, restart it in the game, quit the game, or stop the
collector. A menu or a pause only suspends it, for up to 10 minutes. The laps after the chequered flag still belong to it.

## A race without RaceRoom

`tools/RaceIntelligence.Simulator.RaceRoom` stands in for the game. It drives a race of Hypercar, LMP2 and LMGT3
cars on a made-up circuit and sends it through the real collector: a grid, pit stops, spins with yellow sectors, a
retirement, a lost connection and a finish, with a value in every telemetry channel. Every race is another one, and
the number that it prints drives it again. It needs neither Windows nor the game.

```powershell
$env:Collector__Live__BaseUrl = "http://home-server:5044/"
$env:Collector__Live__ApiKey  = "<your key from the admin portal>"
dotnet run --project tools/RaceIntelligence.Simulator.RaceRoom -- --minutes 15 --cars "Hypercar=8,LMGT3=20" --drive LMGT3
```

| Setting | Default | |
|---|---|---|
| `--minutes` | 15 | How long the race lasts, in the game's own time. In a weekend, practice and qualifying take half of it each |
| `--speed` | 1 | 4 drives it in a quarter of the time, with just as many samples |
| `--seed` | random | The same number gives the same race again |
| `--scenario` | `Random` | `Demo` is always the same race, in which everything happens that a screen has to cope with |
| `--cars` | `Hypercar=8,LMP2=8,LMGT3=14` | The classes that take part, and how many cars of each. 1 to 60 in all |
| `--drive` | the middle of the field | Which car sends its telemetry: a class (`LMP2`), a certain car of it (`LMP2:3`) or a type of car (`"Ferrari 499P"`) |
| `--session` | `Race` | `Practice`, `Qualify`, `Warmup`, `Weekend` for practice, qualifying and race after each other, or `Endless` for one weekend after another. Which of those is on follows from the clock, so everybody with the same settings is in the same one |
| `--track` | `Circuit` | Three made-up ones: `Circuit` (2.5 km, slow corners), `Valley` (4.2 km, flowing) and `Forest` (6 km, fast) |
| `--start` | now | Give two simulators the same time, like `2026-12-24T20:00:00Z`, and the same seed to have two drivers in one race. The one that starts later joins where the race is by then |
| `--server` | 1 | 1 to 9. Another server on the same track, with other people and another race, to see that the live view keeps them apart |
| `--clock` | 60 | What the game's clock shows at the start. Two real games never agree about it |

It only shows the race live. `--ingest` also stores it, at `Collector__Ingest__BaseUrl`.

### Filling a database

`fill` stores weekends from the past, as fast as the server takes them:

```powershell
$env:Collector__Ingest__BaseUrl = "http://localhost:<port of the ingest API>/"
$env:Collector__Ingest__ApiKey  = "dev-local-only-collector-key"
dotnet run --project tools/RaceIntelligence.Simulator.RaceRoom -- fill --weekends 3 --drivers 3
```

There is a weekend every week from 3 January 2026 on, or from the date in `--start`: 10 minutes of practice, 10 of
qualifying and a race of 20, each week on the next track. `--weekends` (3), `--drivers` (3) and `--minutes` (20) say how
much of it there is. The other settings work as above, and `--drive` picks the first of the drivers. It says how much space it needs before it
starts. The default is about 1.4 GB and takes a few minutes, much of it waiting for the rate limit of the ingest API.

The drivers are in the same races, so three drivers and three weekends give nine sessions with three recordings each. As in
real life the clocks of their computers are up to 10 seconds wrong, and they look at the timing at different moments.

The same command always makes the same sessions. If it is stopped halfway, run it again: it adds what is missing.
After a change to the simulator itself, fill an empty database instead.

**Simulated sessions must never get among real ones**, because they look like any other and nothing takes them out again.
So the ingest API refuses them unless `Ingest:AllowSimulated` is on. The AppHost of Option A and the
demo server (see [deployment.md](deployment.md#a-demo-server)) turn it on. Never turn it on
for a server with real sessions. The simulator also asks first, and sends nothing to a server that does not say yes. That
includes one from before there was such a setting.

Each car has a driver who works the pedals: the race goes where they take it, within what the tyres and the engine can do.
`RealismTests` compares eight of the driver's laps with summary numbers of a real race, such as how much of the lap the
throttle is all the way down and how much the suspension moves between two samples. The limits are wide, because the real
race was on another track.

The cars are only roughly like the real ones, and a class is about as fast as it should be against the others. As
in RaceRoom, the live view gets a number for each class and car, and no name. A car reports nothing for what it does
not have, such as the battery of an LMGT3.

The drivers are the same people in every race. Each has a pace, better and worse corners, and is more or less steady
and careful. Their form comes and goes over several laps, so mistakes come in clusters: braking too late, leaving the
track so that the lap does not count, or a spin with a yellow sector. They choose different laps for their stops, and
the tyres' age and the weight of the fuel change their lap times. In `Demo` they make no mistakes of their own.

In practice and qualifying everybody starts in the box and drives runs of a few laps, with a slow lap out of the pits and
one back in, which do not count. The fastest lap decides, and the race starts in the order of the qualifying.

They also have to deal with each other. A car keeps its distance to the one ahead and loses time behind a slower one.
Among cars of a class it takes a braking zone to pass, and it works more often the faster the one behind is. A faster
class, or a car that is a lap ahead, brings out a blue flag and is let by. After a spin or a stop a car waits beside the
line for a gap. There is no contact, no slipstream and nobody defends.

The samples come as from the game: in steps of 2.5 ms, about 62 a second, with a short hole now and then, and a new
distance on the track only 40 times a second.

The physics are simple. They are good enough to see whether a chart works, and say nothing about a real car.

## Replaying a stored session

`RaceIntelligence.Replay.RaceRoom` reads a stored session and publishes it to the hub in the way a collector
does, so the live screens can be tested with a real race. The Replay button is on a stored session's page.
Option A starts the service. In a container setup it needs `RACEROOM_REPLAY_KEY` in `.env`.

- Everybody who recorded the session is in it, each with their own telemetry and only while they were recording. The
  clocks of their computers are put right. Any id of the session or of one of its recordings starts the same replay.
- It only reads the database, and has no way to upload. A replay cannot become a new session.
- Its key opens replays only, and a collector's key cannot open one. Every replay is a live session of its own,
  never part of a race that is being driven.
- The timing is stored twice a second, and the cars move evenly in between.
- Faster means fewer messages for each lap, not more a second. Four times is the most: beyond that, one lost message
  would leave a hole in a lap.
- Browsers reach it through the dashboard's own server (`replayProxy.mjs`), at `/raceroom/replays`.

| Setting | Default | |
|---|---|---|
| `Replay:HubUrl` | `http://localhost:5044/` | The hub, with a slash at the end |
| `Replay:Key` | *(empty)* | The same as the hub's `Live:ReplayKeys:raceroom`. Without it, replays are off |
| `Replay:MaxPlaying` | 2 | How many can play at the same time |
| `Replay:StopsAfter` | `00:02:00` | How long one goes on after the last page that shows it was closed |

## The RaceRoom shared-memory layout

The structs under `src/RaceIntelligence.Connectors.RaceRoom/Interop/` are a hand-written C# port of
the layout RaceRoom publishes in its `$R3E` shared-memory block. The source of record is one file in
the official [r3e-api](https://github.com/kwstudios-sweden/r3e-api) repository:

```
https://github.com/kwstudios-sweden/r3e-api/raw/refs/heads/master/sample-csharp/src/R3E.cs
```

It is vendored by hand — nothing generates or downloads it at build time — and it is cross-checked
against the C header the same repo publishes (`sample-c/src/r3e.h`). Both currently declare API
version **3.5**.

### Why the connector doesn't gate on the version number

Upstream ships no changelog saying which minor version moved which field, so "accept minor ≥ 5"
would be a guess in both directions: it refuses older builds whose layout is in fact identical over
the bytes we read, and it waves through a newer build that inserted a field ahead of one we read —
the case that silently corrupts every value rather than failing.

So the gate is **structural**. The block describes its own layout in its header, and
`R3EVersionGate` compares that description against the compiled structs:

| Header field | Compared against | Catches |
|---|---|---|
| `all_drivers_offset` | offset of `num_cars` (2008) | any field added, removed or resized ahead of the driver array |
| `driver_data_size` | `sizeof(R3EDriverData)` (328) | growth *inside* the driver array, which the offset alone can't see |

The result:

- **Any major-3 build whose layout matches is accepted**, whatever minor it reports — one
  transcription covers many game versions, including ones older than 3.5.
- **A build whose layout has moved is refused**, even if its minor looks new enough, with both
  numbers in the message: `reports its driver data at byte offset 2040, but this connector's
  transcription puts it at 2008`.
- **Major 4 is refused outright.** Upstream reserves majors for exactly the incompatible reshuffle a
  prefix check cannot absorb.

The reported major/minor is still recorded on every session, so data collected under different game
versions stays distinguishable later.

### Re-syncing after a RaceRoom update

If the connector starts refusing to connect with a layout-mismatch message, RaceRoom changed the
block:

1. Diff the current `R3E.cs` (URL above) against `Interop/` field by field.
2. Update the structs, keeping every `*Unused*` reserved field — deleting one shifts everything after it.
3. Update the hand-computed offsets in `R3ESharedRawLayoutTests` to match, and the pinned values in
   `R3EVersionGateTests.ExpectedLayout_MatchesTheHandComputedOffsetsFromR3ECs`.

Those layout tests are the only automated defense against a transcription error — they compute
offsets by hand from the published header and compare against what the CLR actually lays out, so a
wrong field type or position fails the build rather than the race.

---

## Stopping it

**Use Ctrl+C. Don't close the console window.** The upload service does a best-effort final flush of
the open batch on graceful shutdown; closing the window gives Windows only a few seconds before it
kills the process, and the buffer is in memory, so an in-flight batch can be lost.

The archive worker retries transient failures in capture order, including when the HTTP circuit
breaker is open. Permanent failures log an error. On shutdown the worker has up to ten seconds
to drain the queue, subject to the host's deadline. A timeout warning reports the queued items
and any unconfirmed write separately. Check the log for these warnings and queue overflow after
a session.

## Configuration reference

Collector settings bind from the `Collector` section. They're validated on startup, so a bad value
fails immediately rather than silently dropping telemetry mid-race.

The collector itself only reads the simulator. Everything that *sends* that data anywhere is a
**plugin**, configured in its own block under `Collector` and switched on independently:

- **Ingest** — archives telemetry to the ingest API for permanent storage. On by default.
- **Live** — publishes a live view to the dashboard hub for a race engineer to watch. Off by
  default, because it sends this machine's session somewhere other people can see it.

Enabling neither fails at startup: the collector would read the simulator and do nothing with it.

Each plugin validates only its own block, and only when it is switched on — so a publish-only
collector is never asked for an ingest API key it will never send. Plugins are also isolated from
each other at run time: an ingest API outage cannot stop the live view, and an unreachable hub
cannot stop archiving.

The two are deliberately *not* built on a shared sink interface. The archive path is buffered,
ordered and retried, and a sample it drops is gone for good; the live path is conflating and
newest-wins, and a frame it keeps instead of dropping is a stale frame shown to a race engineer as
current. One interface spanning both would force one path into the other's failure mode.

| Setting | Default | Notes |
|---|---|---|
| `PollInterval` | `00:00:00.0166667` | 60 Hz. Feeds both jobs |
| `Ingest:Enabled` | `true` | Archive to the ingest API |
| `Ingest:BaseUrl` | `https://localhost:5443/` | Trailing slash required |
| `Ingest:ApiKey` | *(empty)* | Required when enabled. The driver's key from the admin portal |
| `Ingest:BufferCapacity` | `20000` | Queued items before new samples are dropped and counted |
| `Ingest:MaxBatchSize` | `500` | Flush trigger by size |
| `Ingest:MaxBatchAge` | `00:00:02` | Flush trigger by age |
| `Live:Enabled` | `false` | Publish to the dashboard hub |
| `Live:BaseUrl` | `https://localhost:5444/` | A real `http`/`https` address. Not `ws`, as the scheme is switched when the socket opens, and not a service-discovery name |
| `Live:ApiKey` | *(empty)* | Required when enabled. The same key. Viewing the dashboard is open; publishing is not |
| `Live:ClientId` | *(generated)* | Set once per machine so a restart isn't a new client |
| `Live:ClientName` | *(machine name)* | Label shown in the dashboard's client list |
| `Live:StandingsInterval` | `00:00:00.100` | 10 Hz timing tower. Must not be shorter than `PollInterval` |
| `Live:SlowInterval` | `00:00:01` | Everything else about the car, such as tyres and damage. Must not be shorter than `PollInterval` |
| `Live:ReconnectDelay` | `00:00:01` | First backoff after the socket drops. It doubles until a connection has held for 5 seconds, as the hub refuses a collector only after it has accepted the socket |
| `Live:MaxReconnectDelay` | `00:00:30` | Backoff ceiling |

Override any of them with `Collector__<Block>__<Name>` as an environment variable (e.g.
`Collector__Live__ApiKey`), or via user secrets on the gaming PC. **Don't put a real API key in
`appsettings.json`.**

### Collector keys

Each driver has their own key. An admin creates the driver in the admin portal, allows them to upload
from a simulator, and issues the key. It is shown once, and goes in both `Ingest:ApiKey` and
`Live:ApiKey` of that driver's collector.

- **A recording belongs to the driver whose key created it.** Nobody else can add laps or telemetry to it.
- **Revoking a key takes less than a minute** and does not affect other drivers. An open live
  connection is closed too.
- **A recording driven with another account is stored, but marked.** That needs at least one simulator
  account linked to the driver in the portal. Without one there is nothing to compare.
- **If the identity service is down**, keys used since the ingest API or the hub last started keep
  working. Other collectors are told to try again, and keep their data meanwhile.

### Command line switches

Either job can also be switched from the command line, which is the quickest way to change your
mind for one run:

```powershell
dotnet run --project src/RaceIntelligence.Collector.RaceRoom -- --live             # archive and publish
dotnet run --project src/RaceIntelligence.Collector.RaceRoom -- --live --no-ingest # publish only
```

`--live`, `--no-live`, `--ingest` and `--no-ingest` are shorthands for the corresponding
`Collector:<Plugin>:Enabled` key. `--plugin <id>` and `--no-plugin <id>` do the same for any plugin
by name, including ones added later that never get a shorthand of their own:

```powershell
dotnet run --project src/RaceIntelligence.Collector.RaceRoom -- --plugin Live --no-plugin Ingest
```

Anything without a shorthand still takes the long form —
`--Collector:Live:StandingsInterval 00:00:00.2`.

With `Live:Enabled` off, nothing consumes standings, and the connector is told not to read the
simulator's driver array. That decision is made from the registered plugins rather than by naming
the live plugin, so a future plugin that wants standings gets them without a change to the collector.

Every value a driver uses through a corner is sent at the poll rate, and the rest at
`Live:SlowInterval`. What goes at which rate is the simulator's choice, made in its
`ILiveProjection` (`RaceRoomLiveProjection` for RaceRoom).

### Live hub settings

The hub (`RaceIntelligence.Web`) binds its own settings from the `Live` section.

| Setting | Default | Notes |
|---|---|---|
| `AllowedOrigins` | *(empty)* | **Required, and must list at least one origin.** The browser origins allowed to read the room list and open a viewing socket. Startup fails without it |
| `RoomExpiry` | `00:00:30` | How long a session survives without any collector before the hub forgets it |
| `RoomSweepInterval` | `00:00:05` | How often expired rooms are swept |
| `MaxPublisherMessageBytes` | `524288` | Largest frame accepted from a collector |
| `KeyCheckInterval` | `00:00:20` | How often the key of an open publishing connection is checked again |
| `ReplayKeys:<game>` | *(empty)* | The key that this game's replay service publishes with. It opens replays only. Without one there are none |

It also needs `Identity:BaseUrl` and `Identity:ServiceKey`, as the ingest API does: where the identity
service is, and the key it accepts from other services.

`AllowedOrigins` takes origins, not URLs — scheme, host and port with no trailing slash, exactly as
a browser sends them:

```json
{ "Live": { "AllowedOrigins": [ "http://localhost:3000" ] } }
```

It drives two mechanisms that a browser applies at different moments: a CORS policy on
`GET /api/v1/live/rooms`, and `WebSocketOptions.AllowedOrigins` on the two sockets. **The hub
refuses to start when the list is empty, because an empty list means "accept every origin"** — the
behaviour before the dashboard moved off this host, and one that looks configured while being open
to any page on the internet.

Only browsers are constrained by it. A collector connects with a raw `ClientWebSocket` and sends no
`Origin` header, which is still accepted: origin is a browser's self-report about which page opened
the connection, and it means nothing coming from a program. Publishing is guarded by the collector
key instead.

Three endpoints, with deliberately opposite auth:

| Endpoint | Auth | Purpose |
|---|---|---|
| `GET /live/publish` (WebSocket) | `X-Api-Key` | A collector publishes its session |
| `GET /live/view` (WebSocket) | **none**, origin-checked | A race engineer watches |
| `GET /api/v1/live/rooms` | **none**, CORS | The room list as JSON, identical to what the socket sends |

Publishing is gated and viewing is not because the risks are opposite: a viewer can only read what
someone chose to publish, while a publisher injects the data every race engineer is making decisions
from — and a fabricated timing tower looks exactly like a real one.

Anything that is neither an API route nor a socket is a plain 404. **The hub serves no UI** — see
below.

`RoomExpiry` is measured from the **last frame**, or from when the last collector left if that was later. That
gap is what lets a collector whose socket drops mid-race rejoin the room it was already in, keeping
its room id, its accumulated lap history and every viewer's subscription intact across the reconnect. Viewers
keep the timing and the state of the session that they have until it is back.

A collector that loses its power or its network says nothing. The hub sends a ping after 15 seconds without a word
from it, and takes it out of the room when no answer has come 20 seconds later.

With several collectors in a race, viewers get the timing of one of them. The timing that the others send makes no
new tower.

### What a viewer can say, and what it is sent

Commands are JSON with a `type` discriminator, sent on `/live/view`:

| Command | Payload | Effect |
|---|---|---|
| `watchRoom` | `roomId` or `null` | Subscribe to a room's tower. `null` leaves it |
| `focusDriver` | `driverKey` | Also follow this driver's full-rate channels, also when their collector comes later |
| `unfocusDriver` | `driverKey` | Stop following one driver |
| `subscribeLapHistory` | `driverKey` | Add a driver to the lap-history set |
| `unsubscribeLapHistory` | `driverKey` | Remove one driver from that set |

Both are **sets** without a limit. A lap history costs about one message a minute, and a followed driver sixty a
second. Lap history also works for any driver
in the session, not only one whose own machine is publishing: it is accumulated from the standings
snapshot, which sees every car. Subscribing is answered immediately with what the hub already holds
rather than at the driver's next lap.

The hub keeps no viewer memory across connections, so a reconnecting dashboard replays its
`watchRoom`, `focusDriver` and `subscribeLapHistory` commands.

Messages back carry the same discriminator: `roomList`, `sessionState`, `towerSnapshot`,
`carFrame`, `lapHistory`, `roomMoved`, `error`. Durations are **JSON numbers, never
`TimeSpan` strings**, and the name says the unit: `…Ms` or `…Seconds`. Nulls are omitted — a value the simulator did not report must never
arrive as `0`.

`sessionState` is what is true of the session rather than of any car in it: the layout's length in
metres, from which the dashboard derives each lap's average speed, and the mandatory pit window. It
is sent **once on watching a room, and again only when it changes** — standings arrive at 10 Hz and
this moves perhaps twice in a race, so broadcasting it per frame would turn a low-rate message into
the second-busiest one on the wire. RaceRoom stops saying whether the window is open once a collector's
own car has made its stop, so the hub then asks another collector in the room. Whether a car has made
its stop is in its row of `towerSnapshot`. The unprompted send on subscribing is the other half: a viewer
joining a race whose window opened ten minutes ago has no change left to be told about.

The window's `status` and `unit` cross as **names** (`"Open"`, `"Laps"`) where the per-car pit fields
cross as ints, because this message is cheap enough to spell out and a name cannot drift out of step
with the server the way a hand-maintained table of codes does. Its bounds are already
sentinel-free — the connector turns RaceRoom's `-1` into null, so a banner cannot announce a window
opening on lap −1 — and `unit` must be honoured rather than guessed: the same `25` is lap 25 in a lap
race and the 25-minute mark in a timed one.

`carFrame` is a followed driver's own telemetry: `driverKey`, `capturedAtUtc`, a `rate` (`Fast`
or `Slow`) and a `payload`. The hub checks that the payload is a JSON object and otherwise
never reads it, so its shape is an agreement between one simulator's collector and that simulator's
dashboard. The newest frame at each rate replaces the one before it, never one at another rate, and
the last slow frame is sent straight away to a viewer that starts following a driver.

Publishers declare a `LiveSchemaVersion` in their hello and the hub refuses a version it does not
speak, naming both. **It is pinned at 1 and does not move before the first release tag** — nothing
is deployed, so the wire shape changes in place instead of climbing a version ladder. The handshake
stays anyway, because it turns a stale process left over from an earlier build into a refusal that
names both versions rather than a decode error mid-race. See the versioning rule in `CLAUDE.md`.

---

## The dashboard

The frontends live in `web/`, as npm workspaces with one lockfile:

| Folder | Holds |
|---|---|
| `web/packages/shared` | Everything that is the same for every game: the hub connection, the race, stored sessions, comparing laps, and the tabs and panes |
| `web/apps/raceroom` | RaceRoom's dashboard: its telemetry store, its charts and its own image |
| `web/apps/admin` | The admin portal, which the identity service serves |

Shared code never names a game. An app describes its own in a `SimDefinition`, and ESLint refuses an
import from `packages/shared` into an app. A dashboard lists only its own game's sessions and reads
history from its own game's read API.

RaceRoom's channel types (`app/telemetry/channels.gen.ts`) are generated from
`channels/raceroom-telemetry.channels`. After changing the manifest, run `npm run channels` in `web/`
and commit the result; CI checks that it is current.

A dashboard is a [TanStack Start](https://tanstack.com/start) app on Node, **its own service on its own origin**. The hub no longer serves it, and the browser
opens its WebSocket straight at the hub rather than being proxied through Node.

Direct rather than proxied because it is both the more modular arrangement and the lower-latency
one: a proxy adds a second connection and forces Node's event loop to re-emit every focus frame
sixty times a second, which is jitter as well as delay.

That costs two things, and both are settings rather than assumptions:

- the dashboard has to be told where the hub is — **`HUB_URL`**;
- the hub has to be told which origin to accept — **`Live:AllowedOrigins`**, above.

The session is in the URL (`/raceroom/rooms/$roomId` live, `/raceroom/sessions/$sessionId` stored), so a refresh or a link opens the same
one. The driver followed live is not.

### TypeScript is held at 6, deliberately

`typescript` is the one dashboard dependency not on its latest version, and it is pinned rather than
merely stale. TypeScript 7 is the native compiler rewrite, and `typescript-eslint` refuses to load
against it outright:

```
typescript-eslint does not support TS 7.0.
```

Only linting stops, so the types are checked with 7 all the same: `typescript-compiler` in `web/package.json` is
TypeScript 7, and `npm run typecheck` runs it. Tracking issue:
[typescript-eslint#10940](https://github.com/typescript-eslint/typescript-eslint/issues/10940).

When typescript-eslint supports it, raise `typescript`, remove `typescript-compiler`, and let the typecheck script run
`tsc --noEmit`. Check `npm run lint` and not just `npm run typecheck`.

### Working on it

Under AppHost (Option A) neither setting needs touching: it launches the dashboard as a resource
and wires both directions itself. Standalone, it is two terminals:

```powershell
# Terminal 1 — the hub. Its development settings already allow http://localhost:3000.
dotnet run --project src/RaceIntelligence.Web --launch-profile http

# Terminal 2 — the dashboard, with hot reload.
cd web
npm install
cd apps/raceroom
npm run dev      # http://localhost:3000/raceroom/
```

Both defaults line up on purpose: the dashboard falls back to `http://localhost:5044`, which is the
hub's `http` launch profile, and the hub's `appsettings.Development.json` allows
`http://localhost:3000`, which is the dashboard's default port. Point it elsewhere with `HUB_URL`:

```powershell
$env:HUB_URL = "http://home-server:5044"
npm run dev
```

**`HUB_URL` and `READ_URL` are read at run time in a deployment, and at config time in dev.** A
built dashboard is told both origins by `server.mjs`, which injects them into the document — so the
image is deployment-agnostic and repointing it is a restart. `npm run dev` runs Vite's dev server
rather than `server.mjs`, so nothing injects anything and the value Vite substituted at config time
is what dev uses. That is why AppHost's `HUB_URL` reaches a dev session with no configuration. See
`web/packages/shared/src/config/runtimeConfig.ts`.

In `web/apps/raceroom`:

| Command | Purpose |
|---|---|
| `npm run dev` | Vite dev server with hot reload |
| `npm run build` | Typecheck, then build the client and server bundles into `dist/` |
| `npm start` | Run the built server |

In `web`, for every package and app at once:

| Command | Purpose |
|---|---|
| `npm run channels` | Regenerate the channel types |
| `npm run typecheck` | Types only |
| `npm run lint` | ESLint, then a Prettier formatting check |
| `npm run format` | Rewrite files to Prettier's formatting |
| `npm test` | Vitest |

`dist/` and `node_modules/` are generated and gitignored. **`dotnet publish` no longer builds the
dashboard** — it is deployed as a Node service of its own, so `npm ci`, `npm run build` and
`npm start` on the host that serves it, or a container built from the same three commands
(`web/apps/raceroom/Dockerfile`; see `docs/deployment.md`).

`npm start` runs **`server.mjs`**, not the build output directly. `vite build` emits
`dist/server/server.js`, but that file is not a server — it exports a `fetch` handler and nothing
else, so running it starts no listener and Node exits 0 immediately, which looks like success.
`server.mjs` is the entry that hosts it: it serves the handler with `srvx` and serves the hashed
bundles in `dist/client/` in front of it, since the SSR handler renders references to those files
but does not serve them. It reads `PORT`, `HOST`, `HUB_URL`, `READ_URL` and `REPLAY_URL` at run time,
and refuses to start without the two in the middle. `REPLAY_URL` is where this server, not the browser, reaches
the replay service.

`app/routeTree.gen.ts` is generated from `app/routes/` by the Vite plugin and **is** tracked, so
`npm run typecheck` works without building first. Adding or renaming a route means committing the
regenerated file; CI checks that it is current.

### How it stays fast

The focus stream runs at the collector's full poll rate, and **that data never goes through React
state**. The socket writes into the plain fields of a store, and the charts read it from
`requestAnimationFrame` loops that draw on a canvas. React state holds only the slow-changing half:
the room list, the timing, lap history, slow frames, errors. A `setState` per focus frame would mean a render cycle 60 times a
second, which drops frames on a laptop well before it does on a desktop.

Damage is sent at roughly 1 Hz precisely so it can go through React like the rest: it changes on
contact, not per frame.

### Testing without RaceRoom

The dashboard needs a publisher, not a simulator. Anything that speaks the live contracts works —
the collector itself with `--live`, or a small harness posting synthetic frames. That is how the
tower and focus panel were exercised on a machine with no game installed.

---

## Tests

```powershell
dotnet test --solution RaceIntelligence.slnx --max-parallel-test-modules 1
```

The integration suites each start an Aspire graph. Running one test module at a time avoids
two Vite instances competing for the dashboard directory. With Docker running the whole suite
should pass, with nothing skipped.

Without a running Docker, the Aspire and PostgreSQL integration suites **skip**. That is the only
thing that causes a skip in this repo. If Docker runs and something else goes wrong while starting,
those tests fail. On a build server, where `CI` is set, they never skip.

## Adding a database migration

Until there is a release, each database has one migration, `InitialCreate`, that makes the tables as they are now. A
change to the tables makes it again, and existing databases are wiped
([deployment.md](deployment.md#start-over-with-empty-databases)). Say so in the pull request.

Copy the `migrationBuilder.Sql` at the end of `Up` first, because EF doesn't know about it. It gives the ingest API
the right to delete, and `DatabaseLoginTests` fails without it. Then delete the `Migrations` folder and run:

```powershell
dotnet tool restore
dotnet ef migrations add InitialCreate --project src/RaceIntelligence.Persistence.RaceRoom
```

Put the SQL back at the end of `Up`, and then write the tables to `docs`:

```powershell
dotnet ef migrations script --project src/RaceIntelligence.Persistence.RaceRoom --output docs/raceroom-schema.sql
```

A design-time factory (`RaceRoomDbContextFactory`) exists so this works without starting the
API.

The last command matters. `docs/raceroom-schema.sql` is a generated DDL dump of the migrations, committed
so the schema is reviewable as a schema rather than inferred from entity classes and fluent
configuration spread across a dozen files — a migration shows up in review as the table it actually
creates. It is also what puts the tables and their foreign keys into the knowledge graph, which is
why the graph needs no database running. Regenerate it in the same commit as the migration, or both
the file and the graph keep describing the previous schema.

## Git hooks

The hooks live in `.githooks/` and are tracked in the repository, not in `.git/hooks` — that
directory is not version-controlled, so anything there drifts per machine and never appears in
review. `Directory.Build.props` points `core.hooksPath` at `.githooks` on the first build, so a
fresh clone is configured by `dotnet build` rather than by a setup step someone has to remember.

`post-commit` and `post-checkout` refresh the graphify knowledge graph in the background (a full
update takes several seconds and a commit should not wait for it). Output goes to
`graphify-out/hook.log`. Neither hook can fail a commit — every path exits 0 — and `post-commit` skips during
rebase, merge and cherry-pick. Run `python tools/update-graph.py` after a rebase. Set `GRAPHIFY_SKIP_HOOK=1` to bypass them.

To check or change what git is using:

```powershell
git config --get core.hooksPath      # expect: .githooks
```

## Health endpoints

`/health` and `/alive` are mapped **only in Development** — the stock Aspire guard, since exposing
check details publicly has security implications. Don't expect them to answer on a production
deployment until that's deliberately changed.
