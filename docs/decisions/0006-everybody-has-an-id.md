# 0006 — Everybody in a race is known by their id

**Status:** Accepted
**Builds on:** [0005 — a session that several drivers record](0005-sessions-and-recordings.md).

## Context

Players change their names. RaceRoom gives everybody an id that never changes, but only the drivers who send data were
stored with it. Everybody else was a name, because they had not asked to be recorded. So somebody with a new name was
another person in every comparison, and two people with one name were the same.

## Decision

**Every driver whose id the simulator gives is a row in `drivers`, and their names are in `driver_names`.**

- `drivers` has an id of our own and the simulator's, which is never empty. `session_entries.driver_id` says who drove.
- Every session shows the newest name, also an old one. The newest is the one from the latest session, so a race that is
  uploaded late doesn't bring an old name back.
- `session_entries` also keeps the name from that session. A car without an id has nothing else, and an id can
  be missing in one of two recordings that have to be recognised as the same session.
- Two recordings mean the same car when the driver and the car are the same. Two ids are never the same driver, whatever
  they are called. If one of the two recordings has no id, the name, number and car have to be the same.
- A car without an id is never tied to a driver by its name. The one exception is the car of whoever records, when it is
  the name of the only driver whom the same uploader has recorded with it. So somebody who drives offline is
  still themself, and a namesake with another key is not. This is worked out when it is read. If it were stored, it
  would depend on the order of the uploads, and look like something that the simulator said.
- The simulator's id is not given out by the read API. The live view does use it, to tell the cars apart.

## Consequences

- Whoever hosts this stores the RaceRoom id and the names of people who don't use it. `docs/deployment.md` says so.
- It isn't known yet whether RaceRoom gives the ids of the others in an online race. Its interface has a
  field for it. The hub logs how many it got, and without them the others are known by name as before.
- Other drivers in sessions from before this have no id, and stay known by name.

## Alternatives

- **The simulator's id as the key in every table.** It would be in every row that is about a driver, and in the addresses
  and answers of the read API.
- **The driver as the key of a car in a session.** Computer drivers have no id, and somebody who begins again
  from zero is there twice.
