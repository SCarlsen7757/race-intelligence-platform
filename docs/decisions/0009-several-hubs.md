# 0009 — Several hubs, one keeper, and Redis between them

**Status:** Accepted
**Replaces:** what [0003](0003-deployment-topology.md) says about one hub that keeps nothing. The rest of it stands.

## Context

The live view ran in one program, and all races were in its memory. Whenever it stopped, for an update or by accident, every
race that was being driven began again: a new address, and no laps. Nothing could take over from it.

## Decision

**Several hubs run at the same time, and any of them will do.** A collector or a page connects to one of them through the
gateway, and to another when that one stops.

**One of them is also the keeper.** It decides which collectors are in the same race, and counts the laps. Every hub has a copy
of what the keeper knows, and answers its viewers from that.

**Redis is between them.** It passes on what the hubs and the keeper tell each other, and has two more jobs:

- **It says who the keeper is.** A hub takes the claim for five seconds and renews it each second. Redis refuses what
  anybody else sends or saves as the keeper, so one that was frozen and wakes up changes nothing.
- **It has the races, so that the next keeper goes on with them.** They are saved once a second, and together with
  every list of races that is sent. So a hub never hears of a race that the next keeper doesn't know. The collectors get two minutes to come back.

**Without the address of a Redis a hub works alone,** over the same interface inside the program (`ILiveBus`). Tests use that.

## Not chosen

- **Redis Streams or another queue that keeps messages.** Old timing is worthless. What gets lost is part of what is sent
  again, so nothing has to be delivered later.
- **Every hub works out the races by itself.** They would not always agree, and two pages would show different races.
- **A race belongs to one hub, and everybody in it connects there.** Who is in the same race is only known after they have
  connected, and that hub would again be the one that may not stop.
- **The races in PostgreSQL.** They change every second and are worth nothing afterwards. The hub would also need a login to the
  database.

## Consequences

- The live view needs one more container. **While Redis is away the live view stands still**, and goes on afterwards. Uploads and
  stored sessions don't use it.
- One keeper handles all races. More hubs help with more viewers, and when one stops. They don't help with more drivers.
- All hubs have to be of the same build. A keeper that can't read what another build has saved starts without it.
- When only one of the hubs can't reach Redis, its collectors stay connected to it and what they send is lost. On one server that
  hardly happens. On several, whatever starts the hubs should stop one that says it is unhealthy.
- Hubs on several servers need clocks that agree. A new keeper compares its own time with the times that the one before saved.
- Settings that count something count it for each hub, such as how many connections one address may open.
