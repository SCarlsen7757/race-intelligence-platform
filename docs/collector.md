# Collector

These recording and transmission rules apply to every simulator. See
[RaceRoom](raceroom.md#how-it-answers-the-collectors-questions) for its implementation.

## The main rule

**A collector records only the local player's driving.**

Telemetry is permanent. Afterwards, we can't identify laps from replays or other drivers. If in doubt about who's
driving, send no telemetry. A missing second does less harm than a wrong lap.

## When it records

| In the game | Telemetry and laps | Timing of all cars | The session |
|---|---|---|---|
| Driving, including in the pit lane and after the flag | Yes | Yes | Goes on |
| In a menu or garage while play continues | No | Yes | Waits |
| Paused | No | No | Waits |
| Watching another car | No | Yes | Waits |
| Watching a replay | No | No | Waits |
| The player has only watched so far | No | No | Doesn't start |
| The main menu, or loading | No | No | Waits, or doesn't start |
| The game exits or hangs | No | No | Ends |

**Waits** means the same recording resumes later. Laps that ended in the meantime are sent when the player drives again.
Timing continues without the player so the race result is recorded even if they finish early. The collector sends timing
only when something changes and stops on restart.

### A session starts when

- the player drives,
- the session is stable, as loading can reveal the next session early,
- the game reports fresh data, as its last values may persist after it exits,
- and the player's id is known. The log flags a prolonged wait.

The player's laps from before that are not recorded.

### A session ends when

- the track, layout or session type changes, or a new session of the same type starts,
- the game reports no session outside a menu,
- it is restarted,
- the game quits or hangs, or its values can't be read safely,
- the session stays idle too long,
- or the collector stops.

The flag doesn't end it. When the collector stops, the end is the time of the last sample or timing update.

## What it sends

The connector emits one ordered event stream. Each event has a UTC time, and all but `ConnectionStateChanged` the id of
the recording.

| Event | When | Has |
|---|---|---|
| `SessionStarted` | Once, first | A new recording id, track, layout, kind of session and which one of that kind, player, car, and the versions of the game and connector |
| `TelemetrySampleReceived` | Each valid reading while driving | The game's own sample |
| `LapCompleted` | Once for each of the player's laps | Number, time if known, and whether it counts |
| `StandingsUpdated` | Several times a second | All cars at one instant, the time remaining and the length of the race |
| `SessionEnded` | Once, last | |
| `ConnectionStateChanged` | When the state or the reason changes | What the collector waits for |

- **The recording id** begins with the time (`Guid.CreateVersion7`).
- **Sample numbers** start at 0 and stay consecutive across waits.
- **Discard readings that span two frames.**
- **Emit one event per lap**, even if several laps ended between readings. Never assign one lap's time to another.
- **Other cars' laps** are derived from timing, so the connector omits them.
- **All collectors use the same id for a given driver**, and no two cars in one timing update have the same. The
  player's own is that from `SessionStarted`. If the game supplies no id for a computer driver, derive one from data all
  collectors share and set `IsComputer`. Omit unidentified cars.
- **What the game doesn't report is null**, or `Unavailable`. Never 0 and never a guess.
- **The log** explains why a session waits. It omits the player's id and all names.
- **The connector keeps trying** after any failure, so nobody has to restart it.

## Whose car is it?

When the player watches another car, the game may report its data as the player's.

- **Check every signal unique to the player's car.** A menu alone is unreliable because it can also appear while
  watching.
- **Use an id source that always identifies the player.**
- **The player's car remains theirs** when the game takes control, as it can after the flag.
- **Track the player's car.** The game may report the watched car's slot and name.
- **Never use a watched car's laps, clock or pit stop.** They can suggest extra laps or a restart.
- **If the clock disappears while watching, advance it from its last value** unless paused or nothing moves.
- **Wait for a full reading of the player's car on return.** The first may mix both cars.

## A new simulator

Games rarely document what they report when a player watches another car. **Record the actual data before writing the
rules**. Document it as in [RaceRoom](raceroom.md#what-we-have-seen), with the date and game version. Test each case
online and against the computer.

- [ ] Driving and returning to the garage
- [ ] The on-track menu and a pause
- [ ] Watching a player and a computer driver, from the garage, on the track and after the flag
- [ ] Going back to your own car
- [ ] A replay, during a session and from the main menu
- [ ] A restart while driving, in a menu and while watching
- [ ] The flag in lap-based and timed races
- [ ] From one session to the next
- [ ] Joining mid-session as a spectator
- [ ] Quitting the game while driving and from a menu

Note which car the data describes, which ids appear and whether the clock and other cars keep moving.

Then test every row in the table above. Test each sign of another car in isolation so one can't mask a fault in another.
