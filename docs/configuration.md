# Configuration

An invalid value prevents startup. The error names the setting.

## Collector

The `Collector` section has three sources. Later values override earlier ones:

1. `appsettings.json` beside the program. The [admin portal makes it](deployment.md#add-drivers).
2. Environment variables, such as `Collector__Live__ApiKey`.
3. The command line, such as `--Collector:Live:StandingsInterval 00:00:00.2`.

| Setting | Default | |
|---|---|---|
| `PollInterval` | 60 Hz | How often the game is read |
| `Ingest:Enabled` | `true` | Store the session. `--no-ingest` turns it off |
| `Ingest:BaseUrl` | | Required, and ends with a slash |
| `Ingest:ApiKey` | | Required. The driver's key |
| `Ingest:BufferCapacity` | `20000` | Queue size in items before samples are dropped |
| `Ingest:MaxBatchSize` | `500` | Send after this many samples |
| `Ingest:MaxBatchAge` | `00:00:02` | Maximum batch age |
| `Live:BaseUrl` | | Required, and ends with a slash. `http` or `https`, not `ws` |
| `Live:ApiKey` | | Required. The same key |
| `Live:ClientId` | *(new at each start)* | Reuse this UUID to identify the collector across restarts |
| `Live:ClientName` | `Collector` | Shown until the driver is known. **Everybody can see it** |
| `Live:StandingsInterval` | `00:00:00.1` | Longest time between timing updates. Storing needs one every 0.5 seconds |
| `Live:SlowInterval` | `00:00:01` | Update interval for slow data such as tyres and damage |
| `Live:ReconnectDelay` | `00:00:01` | Initial retry delay. Doubles on each retry |
| `Live:MaxReconnectDelay` | `00:00:30` | The longest wait |

Both update intervals must be at least `PollInterval`.

## Ingest API

| Setting | Default | |
|---|---|---|
| `Ingest:AllowSimulated` | `false` | Allow [race simulator](race-simulator.md) sessions. Keep off on servers with real sessions |
| `Identity:BaseUrl`, `Identity:ServiceKey` | | Required. Identity service URL and key |
| `ConnectionStrings:raceintel` | | Required. The database |

## Live hub

| Setting | Default | |
|---|---|---|
| `Live:RoomExpiry` | `00:00:30` | How long to keep a room without collectors |
| `Live:RoomSweepInterval` | `00:00:05` | How often the hub closes expired rooms and sends the list. Limit 5 seconds. Pages reconnect after 15 seconds of silence |
| `Live:MaxPublisherMessageBytes` | `524288` | The largest message from a collector |
| `Live:KeyCheckInterval` | `00:00:20` | How often the hub rechecks each publisher's key |
| `Live:ReplayKeys:<game>` | | The replay service key for this game. Required for replays |
| `Identity:BaseUrl`, `Identity:ServiceKey` | | Required |
| `ConnectionStrings:redis` | | Needed for more than one hub |

## Replay service

| Setting | Default | |
|---|---|---|
| `ConnectionStrings:raceintel` | | RaceRoom's database. Required |
| `Replay:HubUrl` | `http://localhost:5044/` | Ends with a slash |
| `Replay:Key` | | The same as the hub's `Live:ReplayKeys:raceroom`. Without it, replays are off |
| `Replay:MaxPlaying` | `2` | Maximum concurrent replays |
| `Replay:StopsAfter` | `00:02:00` | How long a replay runs without viewers |

## Dashboard

Set `PORT`, `HOST` and `REPLAY_URL` (the replay service URL). For car class settings, see
[Deployment](deployment.md#classes-that-count-as-one).

## The server

See `.env.example` for container settings.
