# API

- [Read API](#read-api): stored sessions, over HTTP
- [Live hub](#live-hub): races in progress, over a WebSocket

Both are public. Formats may change without notice until the first release.

## Read API

Prefix each path with `/raceroom`, as in `/raceroom/api/v1/sessions`. Errors use
[problem details](https://www.rfc-editor.org/rfc/rfc9457).

| `GET /api/v1/…` | Returns |
|---|---|
| `sessions` | Sessions, newest first, with everyone who recorded them |
| `sessions/{id}` | One session by session or recording id |
| `sessions/{id}/timing` | Grid and final positions, laps and pit visits for each car |
| `recordings/{id}/laps` | The driver's laps |
| `recordings/{id}/telemetry/laps` | Which laps have samples |
| `recordings/{id}/telemetry` | Samples of chosen laps |
| `recordings/{id}/telemetry/trend` | The whole recording in about 2,000 steps |
| `recordings/{id}/operating-windows` | Best temperatures for each tyre and brake. RaceRoom only |
| `recordings/{id}/map-lap` | The recording and lap to draw the track from, if there is one. It can be another recording. RaceRoom only |
| `recordings/{id}/pedals-and-gears` | Pedal and gear use per lap. RaceRoom only |

### Sessions

`limit` defaults to 25, with a maximum of 200. If the response includes `nextBefore` and `nextBeforeId`, pass them as
`before` and `beforeId` for the next page.

### Samples

`recordings/{id}/telemetry?lap=1,3&channels=speed,throttle`

- Each lap has a `sampleCount` and a list of that length per channel. Missing values are `null`. The API omits channels
  with no values on that lap.
- Request up to 8 laps of at most 36,000 samples each.
- `every=9` returns one ninth of the samples for statistics across any number of laps, up to 36,000 samples in total.
  Runs of eight consecutive samples let you measure changes between samples.

### Trend

`recordings/{id}/telemetry/trend?channels=fuelLeft&highest=brakeTempFl`

`channels` returns one sample per step. `highest` returns the peak within each step, capturing brief spikes.
`lapNumbers` identifies the lap for each step.

### Pedals and gears

`recordings/{id}/pedals-and-gears?pressed=5&full=95`

Counts samples per lap for full throttle, braking, neither pedal, both pedals and each gear. Limits are percentages.

### Caching

Samples, trends and pedal and gear use have an `ETag` when the response is at most 16 MB. The browser asks each time and
gets a 304 if nothing has changed.

## Live hub

| Address | Key | For |
|---|---|---|
| `/live/view` | None | Watching, over a WebSocket |
| `/live/rooms` | None | The list of live sessions, as JSON |
| `/live/publish` | `X-Api-Key` | Collectors, over a WebSocket |

The page and hub must share a host and port. Collectors send
[MessagePack](../src/RaceIntelligence.Live.Contracts/Publish/), starting with a `LiveHello`. Viewers send and receive
JSON with a `type`. The fields are in
[`LiveViewMessage.cs`](../src/RaceIntelligence.Live.Contracts/View/LiveViewMessage.cs).

### Commands

| `type` | With | Does |
|---|---|---|
| `watchRoom` | `roomId`, or `null` to leave | Sends the session's timing |
| `focusDriver`, `unfocusDriver` | `driverKey` | Starts or stops the telemetry of a driver who runs a collector |
| `subscribeLapHistory`, `unsubscribeLapHistory` | `driverKey` | Starts or stops any driver's laps |

You can follow any number of drivers. The hub sends the available data at once. `watchRoom` clears all other
subscriptions, so send them again after it, also after a reconnect or `roomMoved`.

### Messages

| `type` | Sent | Has |
|---|---|---|
| `roomList` | Every 5 seconds, and when it changes | The live sessions |
| `sessionState` | On joining and on changes | Track length, pit window and race length |
| `towerSnapshot` | 10 times a second | The timing of every car |
| `carFrame` | `Fast` up to 60 Hz, `Slow` 1 Hz | A followed driver's telemetry |
| `lapHistory` | After each lap | All of the driver's laps, or the last 512 with `truncated` set |
| `roomMoved` | When two rooms merge | The room to watch instead |
| `error` | | `code` for software, `message` for users |

- **Every message is complete.** Each update replaces the previous one, so slow viewers still get the current state.
- **Durations are numbers**, and the name has the unit: `…Ms` or `…Seconds`.
- **Values the game didn't report are left out**, or `null` in a table.
- **`towerSnapshot.drivers` is a table**: `{"columns": ["driverKey", "position"], "rows": [["7", 1], ["12", null]]}`.
  Sending column names once per table helps keep messages within the 32 KB compression window.
- **`towerSnapshot.ageSeconds`** gives the age of the timing data at transmission. The two computers' clocks may differ.
- **`pitWindow.unit`** tells you whether 25 means lap 25 or minute 25.
- **`carFrame.payload` is game-specific.** The hub forwards it unchanged.
