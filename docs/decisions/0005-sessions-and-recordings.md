# 0005 — A session that several drivers record

**Status:** Accepted
**Builds on:** [0001 — per-simulator storage](0001-per-sim-storage.md) and
[0004 — shared code and per-game services](0004-shared-code-and-per-game-services.md).

## Context

A collector called what it recorded a session, and gave it an id. Two friends in one race were therefore
two sessions that had nothing to do with each other. Each had a copy of everybody's timing, neither could
be compared with the other as the same race, and a race with three collectors was in the list three times.

A simulator does not have to tell which game server a player is on, and RaceRoom does not.

## Decision

**A session is what happened on the game server. A recording is what one driver's collector sent about it.**

| | Belongs to |
|---|---|
| Track, type, first or second race, and the rules, such as fuel and tyre rates | the session |
| Timing and laps of every car, and who drives it | the session |
| Game version, and what the simulator only says about the own car | the recording |
| Telemetry, temperature ranges | the recording |

- The collector gives out the id of the **recording**, because it sends telemetry before it knows whether
  anything has been stored. It never knows the id of the session. The server finds that.
- Only the one who made a recording can add to it. Nobody owns a session.
- A session has the id of its first recording, which is the one with the lowest id, as that begins with the time. A
  collector may count on neither: it only knows its recording.
- A session has no end of its own. It ends when the last of its recordings does, and storing that as well could
  only be wrong.
- Who is in the same session is decided by comparing what the collectors see. Nobody enters a code. The hub and the
  ingest API each decide for themselves, because a collector can use only one of them.
- The hub looks at one moment (`SessionMatcher`): the cars are in the same places and the same time is left. Stored
  recordings can come hours apart from computers whose clocks are not right, so there it is not known which moments are
  the same. `SessionJoin` compares when each car ended its laps instead. That gives the difference of the clocks as well.
- Every recording begins as a session of its own. When its timing shows that another session is the same one, the later
  of the two goes: its rows are moved to the other, or deleted when that has them already. Of what drivers
  send, this is the only thing that the ingest API may delete, and never telemetry or a recording. It happens after the
  upload is stored. When it fails, the next lap, the end of the recording or the hourly look at the last day does it.
- When it isn't certain they stay apart. A wrong match would mix two races, and nothing could take them apart again.

## Consequences

- Addresses say which of the two is meant: `/api/v1/recordings/{id}/telemetry`, and
  `/api/v1/sessions/{id}/timing`.
- What only makes sense for one driver must not go in a table of the session. Which car the telemetry comes from is
  therefore on the recording, as `entry_number`, and a lap names the recording that has its telemetry.
- A lap is one row, put together from what the timing says about everybody and what the driver's own collector says
  about them. The latter decides, in whichever order they come.
- Every collector numbers the cars itself. `recording_entries` says which car of the session is meant, so joining does
  not have to change the timing, which is the most rows by far.
- The timing of a moment is stored once, from the earliest recording that has it. Another one's fills the gaps. So the
  result is the same whoever uploads first, and a lost connection leaves no hole while somebody else still records.
- What belongs to a session has the clock of its first recording. `recordings.clock_ahead` says how far another one is
  ahead. Telemetry is never changed, so whoever puts it beside the timing has to add that.
- An old address of a session leads to the one that it became part of.
- A driver who begins again from zero is another entry, or their new laps would replace the old ones. One who loses the
  connection and comes back into the same race is the same entry, with two recordings.
- Somebody who only watches is not joined, because nobody sees them in the race. Neither is somebody who leaves before
  three laps are done by all cars together.
- Wear rates are on the session and the driver on the car in it, so no index can cover both. The one that did
  was not used by any query, and is gone.

## Alternatives

- **Keep `sessions` as it was and add a group above it.** Less to rename, but "session" would then mean one
  driver's part of a session for good, in every table and address.
- **Let the collector find the session.** It would need to know about the other collectors, and an upload could
  not start before they agreed.
