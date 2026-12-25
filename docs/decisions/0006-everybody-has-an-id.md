# 0006 — Everybody in a race is known by their id

**Status:** Accepted
**Builds on:** [0005 — a session that several drivers record](0005-sessions-and-recordings.md).

## Context

Players change their names. RaceRoom gives every player an id that never changes, but only those who send data were
stored with it. Everybody else was a name. So somebody with a new name was another person in every comparison, and two
people with one name were the same.

Computer drivers have no id. Every place that allowed for a car without one needed a second way to tell who it was: by
name, number, slot, or a guess. Most mistakes were made there.

## Decision

**Every car in a session has a driver, who is a row in `drivers`. Their names are in `driver_names`.**

- `drivers` has an id of our own and the simulator's. Neither `sim_driver_id` nor `session_entries.driver_id` can be empty.
- A RaceRoom id above 0 is a player. Without one for the first five seconds it is a computer driver, with
  `is_computer`. The game has no field that says so for each car.
- The connector makes the id of a computer driver from its name and the number of its livery, because two in one race
  can have the same name. Every collector makes the same one, and nothing else takes it apart.
- A car that is neither is left out. A driver whose own id the game doesn't give is not recorded or shown live.
- A car keeps its driver, whatever is uploaded about it later. Two recordings mean the same car when the driver and the
  kind of car are the same.
- Every session shows the newest name, also an old one. The newest is the one from the latest session, so a race that is
  uploaded late doesn't bring an old name back.
- The read API gives the simulator's id only of a driver who recorded the session, so that exported laps can be told
  apart in other programs. Of everybody else in the race it gives our own id. The live view tells the cars
  apart by the id that the connector gives them: that of the account, or the one it made for a computer driver.

## Consequences

- Whoever hosts this stores the RaceRoom id and the names of people who don't use it. `docs/deployment.md` says so.
- It has not been seen yet what RaceRoom gives for the others in an online race. If it gives no ids for them, they are
  stored as computer drivers, and recordings of one race are not joined. The collector's log says how many players and
  computer drivers it saw.
- A database with cars that were stored without an id can't be converted, because it isn't known whether they were
  players. The migration stops and changes nothing.
- A computer driver with the same name in another livery is another driver.

## Alternatives

- **The simulator's id as the key in every table.** It would be in every row that is about a driver, and in the addresses
  and answers of the read API.
- **The driver as the key of a car in a session.** Somebody who begins again from zero is there twice.
- **Computer drivers only as a name in the session.** The driver could then be empty again, in every query and every page.
