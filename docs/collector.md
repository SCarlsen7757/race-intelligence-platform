# How a collector behaves

When a collector records, and what it sends. This is the same for every simulator. Each game says these things in its own
way, and finding out how is the work of its connector. If a game needs another rule, change this page in the same pull
request.

How the code is written is in [patterns.md](patterns.md#collector), and what a new simulator needs besides a connector is in
[ADR 0004](decisions/0004-shared-code-and-per-game-services.md).

---

## The one rule

**A collector records what the player at this computer drives, and nothing else as if it were that.**

Telemetry is stored for good and compared later. Laps of somebody else, or of a replay, can't be told apart afterwards.
So when it isn't certain that the player drives, nothing of the car is sent. A second that is missing does less harm than a lap
that is wrong.

---

## When

| What happens in the game | Telemetry and laps of the own car | Timing of all cars | The session |
|---|---|---|---|
| The player drives, also in the pit lane and after the flag | Yes | Yes | Goes on |
| In a menu or the garage, while the game goes on | No | Yes | Waits |
| The game is paused | No | No | Waits |
| Another car is watched, driven by a player or by the computer | No | Yes | Waits |
| A replay is watched | No | No | Waits |
| The player has only watched so far | No | No | None starts |
| The main menu, or loading | No | No | None starts. One that was there waits, until the game names another session |
| The game has quit or hangs | No | No | Ends, as soon as the collector can tell |

The timing goes on without the player, because a race that somebody finishes and then watches would otherwise keep the result
from the moment they left the track. It is only sent when something has moved, as a game that has quit can leave its last
values behind. If the session is restarted meanwhile, nothing more is sent until the player drives: that is another recording.

**Waits** means that the same recording goes on afterwards, with the same id and the next numbers. A menu is not the end of a
session: when it was, one qualifying session became six. Going from one reason for waiting to another, such as from the menu to
watching somebody, doesn't start the time over.

In this page a session is what the collector sees of it, which is one **recording**. Several people can record the same
session. The server finds that out, and the collector doesn't try to ([ADR 0005](decisions/0005-sessions-and-recordings.md)).

### A session starts when all of this is true

- The player drives, and doesn't watch.
- The session has settled. A game can show the next one while it still loads.
- The game gives new values. One that has quit can leave its last values behind, and they look like somebody driving.
- The player's own id is known. Without one nothing is recorded, and after a while the log says so
  ([ADR 0006](decisions/0006-everybody-has-an-id.md)).

Laps that were counted before that are not laps that were recorded.

### A session ends when one of these is true

- The track, the layout or the kind of session is another one, or it is the next of the same kind.
- The game says that there is no session, and doesn't say that it is in a menu.
- It was restarted. Everything else can look the same then, so find out how the game shows it.
- The game has quit or hangs, the connection is lost, or its values can't be read safely any more.
- It has waited too long while nothing moves. There must be a limit, as a game that quits from a menu may look like one that
  is paused. While the race goes on without the player, the time doesn't count.
- The collector stops. The recording then ends at its last sample or timing, and not now. The collector does that itself.

The chequered flag doesn't end it. The lap after it still belongs to it.

---

## What

The connector gives one stream of events, in the order in which it sees them. Each has the time in UTC when it was seen, and
all that belongs to a recording has its id. What becomes of them, such as uploading them or showing them live, is the same for every
game and not the connector's concern.

| Event | When | What is in it |
|---|---|---|
| `SessionStarted` | Once, before the first sample, lap or timing | A new recording id, track, layout, which kind of session and which one of that kind, the player's id, the car, and the versions of the game and the connector |
| `TelemetrySampleReceived` | For each good reading while the player drives | The game's own sample, about the own car only |
| `LapCompleted` | Once for each lap of the own car | Its number, its time if known, and whether it counts |
| `StandingsUpdated` | Less often, as it changes slowly | All cars at one moment, what is left of the session, and how long the race is |
| `SessionEnded` | Once. Nothing of the recording comes after it | Which recording |
| `ConnectionStateChanged` | When the state or the reason is another one | What the collector waits for, for the log |

- **The recording id** begins with the time (`Guid.CreateVersion7`), as the lowest one is the first of a session.
- **Samples** are numbered from 0, one by one, also after a wait. The number tells a sample apart when it is sent again.
- **A reading that is half of one moment and half of the next** is thrown away.
- **Laps:** when several have ended since the last look, each gets an event. A lap never gets the time of another one. Laps that
  ended while the session waited come when the player drives again. The laps of everybody else are worked out from the
  timing, so a connector doesn't send them.
- **Timing** has all cars from the same moment. The player's own car has the id from `SessionStarted`.
- **A driver is known by their id**, never by their name, and every collector gives the same driver the same one. That is how
  the server finds out that two people were in one race. No two cars have the same at one moment. A computer driver without
  an id gets one that every collector makes in the same way, and is marked as a computer driver. A car of which nobody can say
  who drives it is left out.
- **What the game doesn't say is null**, or `Unavailable` where there is such a value. Never 0 or a guess: a car without a lap
  count has not done 0 laps.
- **The log says why a session waits**: a menu, a replay or another car. It never has the player's id or somebody's name in it.
- **The connector keeps trying** when the game isn't running, the connection is lost or something unexpected goes wrong. Nobody
  should have to start the collector again.
- What only this game knows goes in its own sample, or in `Details`. See
  [Every simulator owns its telemetry](architecture.md#every-simulator-owns-its-telemetry).

---

## Whose car is it?

A game can give the car that is watched in the place where it otherwise gives the player's. RaceRoom does. So "the car" in the
telemetry is not always the player's.

- **Look for what is only there for the player's own car**, and take all of it together. Don't count on one sign that happens to
  be there as well, such as "in a menu".
- **Take the player's id from where it is always the player's.** From a car only when it is certain that
  the player drives it.
- **A car that the computer drives is not somebody else's for that reason alone.** A game can take over the player's own car at
  the flag, and the last lap would be lost.
- **When the game gives no clock while another car is watched, count on from its last one**, but not in a pause or
  while nothing moves. Only the connector can see that. The game's own clock is taken again when it is back.
- **Remember which car is the player's.** The game can give the slot and the name of the watched car as if they were the
  player's, and in the timing that car would be taken for them.
- **Send nothing about the pit stop or the lap from a watched car's values.**
- **Never compare laps or the clock of a watched car with those of the own car.** They would look like laps that were
  driven, or like a restart.
- **Going back to the own car, wait until a whole reading is about it again.** One that is taken while the game changes can have
  the player's id with the other car's laps. After an ordinary pause there is nothing to wait for.

---

## A new simulator

The documentation of a game seldom says what happens when somebody watches another car. RaceRoom's doesn't. So **record what the
game really gives before writing the rule**, and write down in the connector what was found, with the date and the version
of the game. Go through these, online and against the computer:

- [ ] Driving, and then back to the garage
- [ ] The menu on the track, and a pause
- [ ] Watching a player and watching a computer driver, from the garage, on the track and after the flag
- [ ] Back to the own car after watching
- [ ] A replay, during a session and from the main menu
- [ ] A restart while driving, in a menu and while watching
- [ ] The flag, in a race by laps and in one by time
- [ ] From one session to the next, such as from qualifying to the race
- [ ] Joining a session that is under way, and only watching it
- [ ] Quitting the game while driving and from a menu

Note for each: whose car the values are about, which ids are there, whether the clock and the time that is left go on, and
what the other cars do.

Then every row under [When](#when) gets a test with those values. Test each sign of another car alone, with the others
as if the player drives. Otherwise one sign can hide that another doesn't work.

---

## How RaceRoom does it

| Question | RaceRoom's answer |
|---|---|
| Is it the own car? | The player block has an id or a clock. The car is not controlled by another player, and has no other player's id |
| In a menu, paused or in a replay? | `game_in_menus`, `game_paused`, `game_in_replay`, and a replay that controls the car |
| Which session is it? | Track, layout, `session_type` and `session_iteration`. The same for 1 second means that it has settled |
| Does it give new values, or has it been restarted? | `game_simulation_ticks` moves, or goes back. When it stands still for 5 seconds while driving, the game is gone |
| Is a whole reading about the own car? | After another car, or when the slot is another one, `game_simulation_ticks` has to move first, and it is never 0. Nothing is sent until then |
| Does the race go on without the player? | Not paused, no replay, and the clock, the time that is left or anything about a car is another one |
| Was it restarted while the player didn't drive? | One of these, looked at the whole time and once more before the session goes on: the clock went back. A race that was on waits for its start again. The player has fewer laps. Nobody has as many laps as before, at least two others have fewer, and that within 10 seconds, also when the player is back in between. While the race is on, there are more than 5 seconds more left than before, and at least 5 were left |
| Are the cars from one moment? | `game_simulation_ticks` is the same before and after. It is 0 while another car is watched, and then all cars are read twice, and the block again |
| How long does a session wait? | 10 minutes in which nothing moves |
| Who is the player? | `player.user_id`, and otherwise the id of the car |
| How often is it read? | The car 60 times a second, all cars 10 times a second |
| Which lap has a time? | Only the newest. The game says nothing about the ones before it |

The clock and the time that is left can come from a slightly earlier reading than the cars.

- **What was found:** the remarks on `Player` in `src/RaceIntelligence.Connectors.RaceRoom/Interop/R3ESharedRaw.cs`
- **The rules:** `RaceRoomTelemetrySource.cs` and `R3ESessionProgress.cs` in `src/RaceIntelligence.Connectors.RaceRoom`
- **The tests:** `RaceRoomTelemetrySourceStateMachineTests`, `RaceRoomTelemetrySourceFieldTimingTests` and
  `R3ESessionProgressTests`
- **The times above:** `RaceRoomConnectorOptions`

Not found out yet, so the tests use what we expect:

- What it gives in a replay. When a replay names another session, the recording ends and doesn't wait.
- What it gives when another car is watched from the track, or after the flag.
- What a restart looks like while another car is watched. It is missed when none of the signs above was seen: the
  clock has passed the old one before the player drives again, the wait for the start came between two looks, the player and all
  others but one had done no lap, and the time that is left went up by 5 seconds or less, was less than 5 seconds, or isn't
  there. Another car only counts when it still has the same slot, id and livery. When one car has lost its laps the timing
  waits a second for the others, so a restart that takes longer leaves some of its timing in the old recording.
- What the time that is left does in a race by time after the clock has run out.
