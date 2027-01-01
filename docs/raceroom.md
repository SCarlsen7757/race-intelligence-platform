# RaceRoom

How the connector reads RaceRoom and how the game behaves. [Collector](collector.md) covers the rules for all
simulators.

## Shared memory

On Windows only, RaceRoom publishes its state in the `$R3E` shared memory block. The structs in
`src/RaceIntelligence.Connectors.RaceRoom/Interop/` are hand-written copies of
[`R3E.cs`](https://github.com/kwstudios-sweden/r3e-api/blob/master/sample-csharp/src/R3E.cs), version 3.5.

### Which versions are accepted

No list maps field changes to versions, so within major version 3 the connector compares layouts (`R3EVersionGate`). The
block describes itself:

| Field in the block | Must equal | Finds |
|---|---|---|
| `all_drivers_offset` | The offset of `num_cars` in our structs | A change before the list of drivers |
| `driver_data_size` | The size of `R3EDriverData` | A change inside the list |

- **Major version 3 is accepted if the layout matches**, regardless of minor version.
- **Layout mismatches are logged with both values** and rejected, as are other majors.
- **If either number is 0 or less**, the minor version must be at least 5.
- **Fields that swap places without changing the sizes are not noticed.** Compare the header after a big update.

Every recording stores the version that the game reported.

### After a game update

When the log says that the layout doesn't match:

1. Compare the current `R3E.cs` with `Interop/`, field by field.
2. Update the structs. Keep all `Unused` fields to preserve later offsets.
3. Copy the offsets from the published header into `R3ESharedRawLayoutTests` and `R3EVersionGateTests` by hand so the
   tests catch errors in the structs.

## Special values

RaceRoom uses -1 for "not available". The connector maps it to null **field by field**. A steering angle of -1.0 means
full left lock.

## How it answers the collector's questions

| Question | Answer |
|---|---|
| Is this the player's own car? | The player block has an id or clock, no other player controls the car, and it doesn't have another player's id |
| Menu, pause or replay? | `game_in_menus`, `game_paused`, `game_in_replay`, or a car controlled by a replay |
| Which session is it? | Track, layout, `session_type` and `session_iteration` must stay the same for 1 second |
| Is the game still running? | If `game_simulation_ticks` stalls for 5 seconds while driving, assume the game has stopped |
| Is the frame intact? | `game_simulation_ticks` matches before and after the read. It's 0 when watching another car, so read all cars twice |
| Is it the player's car again? | After watching another car or changing slots, wait for `game_simulation_ticks` to change |
| Does the race go on without the player? | No pause or replay, and the clock, time remaining or a car's data has changed |
| How long does a session wait? | 10 minutes without any change |
| Who is the player? | `player.user_id` or the car's user id |
| How often is it read? | Player's car at 60 Hz, all cars at 10 Hz |
| Which lap has a time? | Only the latest. The game omits earlier times |

While driving, a drop in `game_simulation_ticks` signals **a restart**. When the player isn't driving, and when they
come back, any of these signals one:

- The clock went back.
- The race returns to a pre-start phase.
- The player has fewer laps.
- Within 10 seconds, all cars with laps lose laps, including at least two other cars.
- During a race, time remaining rose by over 5 seconds from at least 5 seconds.

See `RaceRoomTelemetrySource` and `R3ESessionProgress` for the logic and `RaceRoomConnectorOptions` for timings.

## What we have seen

**Watching another car** (API 3.6, 30 December 2026, from the garage; other players online, a computer driver offline):

- The player's id, the tick counter and the simulation time in the player block are 0 the whole time.
- Everything else in the block is about the watched car: name, car, laps, speed and position.
- `control_type` was 2 for a player and 1 for a computer driver.
- Throttle and fuel read 0 for a player but seemed real for a computer driver.
- All values switch in one frame both ways. The driver list and time remaining keep updating.
- `game_in_menus` was 1.

**Still unknown.** Tests rely on assumptions.

- What replays report.
- What it reports when watching another car from the track or after the flag.
- How to detect a restart while watching another car. Without any of these signs, the connector misses it.
- What the timer shows after a timed race runs out of time.
- Whether online races report every player's id. Without ids, players are stored as computer drivers and recordings of
  the same race stay separate.

## Cars and tracks

RaceRoom reports only numeric ids for cars, classes and liveries. We keep the developer's list of names unchanged in
`src/RaceIntelligence.Ingest.RaceRoom/r3e-data.json`. To update it:

```powershell
python tools/update-raceroom-data.py
```

Then update the dashboard names from `web/`.

```powershell
npm run names
```

Commit both files. The ingest API updates the database the next time it starts.
