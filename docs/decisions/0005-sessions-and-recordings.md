# 0005 — A session that several drivers record

**Status:** Accepted. The two tables are built. Drivers are not joined in storage yet: each recording still
gets a session of its own.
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
| Track, type, first or second race, fuel and tyre rates | the session |
| Timing and laps of every car | the session |
| Driver, car, game version, capabilities, the simulator's own details | the recording |
| Telemetry, temperature ranges | the recording |

- The collector gives out the id of the **recording**, because it sends telemetry before it knows whether
  anything has been stored. It never knows the id of the session. The server finds that.
- Only the one who made a recording can add to it. Nobody owns a session.
- A session has the id of the first recording of it. Nothing may count on that: whoever has a recording and
  needs the session looks it up.
- A session has no end of its own. It ends when the last of its recordings does, and storing that as well could
  only be wrong.
- Who is in the same session is decided by comparing what the collectors see, with `SessionMatcher`. Nobody
  enters a code. The live hub does this already.

## Consequences

- Addresses say which of the two is meant: `/api/v1/recordings/{id}/telemetry`, and
  `/api/v1/sessions/{id}/timing`.
- What only makes sense for one driver must not go in a table of the session. Which car the telemetry comes from is
  therefore on the recording, as `entry_number`, and a lap names the recording that has its telemetry.
- A lap is one row, put together from what the timing says about everybody and what the driver's own collector says
  about them. The latter decides, in whichever order they come.
- The numbers of the cars and of the moments in the timing are each collector's own. Before two recordings can share a
  session, they have to be translated, or the timing of one would be taken for that of the other.
- Wear rates are on the session and the driver on the recording, so no index can cover both. The one that did
  was not used by any query, and is gone.

## Alternatives

- **Keep `sessions` as it was and add a group above it.** Less to rename, but "session" would then mean one
  driver's part of a session for good, in every table and address.
- **Let the collector find the session.** It would need to know about the other collectors, and an upload could
  not start before they agreed.
