# Race Intelligence Platform

A self-hosted telemetry platform for sim racing. It records your driving and lets your friends follow the race live as
your race engineers.

It supports [RaceRoom Racing Experience](https://www.raceroom.com) and can be extended to other simulators.

## What you can do

- **Follow a race live.** Timing, gaps, sectors and pit stops for every car, and where a car would rejoin after a stop.
- **Watch the car.** Pedals, speed, tyres, brakes, fuel and damage for anyone running the collector.
- **Compare laps.** Overlay two laps of the same track layout, even from different drivers and sessions, to see where
  time was lost.
- **Study a session.** Race pace, stints, tyre wear and fuel, lap by lap.
- **Replay it.** Watch a stored session on the live screens.
- **Arrange your own screens.** Choose the charts, save the layout and share it as a file.

We plan to automate analysis and strategy and add an AI race engineer to explain both. Recorded telemetry stays
unchanged, so you can test new ideas on past races. See the [roadmap](docs/roadmap.md).

## How it works

```
Gaming PC                     Your server                        Browser

RaceRoom                      ingest API ──► PostgreSQL
   │                              ▲               │
   ▼                              │               ▼
collector ──── recording ─────────┘           read API ───────► stored sessions
   │
   └────────── live view ───► live hub ───────────────────────► live race
```

The collector runs with the game on Windows. Everything else runs in containers on a server of your own.

## Try it

You need Docker with Compose 2.24.4 or later. Start a server with simulated races. No game required.

```bash
sh deploy/demo.sh
```

Open <http://localhost:3300/raceroom/>. The first run takes a few minutes to populate the database.

## Documentation

**Understand it**

- [Architecture](docs/architecture.md): the parts, and how data moves between them
- [Decisions](docs/decisions.md): what we chose, and why
- [Data model](docs/data-model.md) and [API](docs/api.md)
- [Roadmap](docs/roadmap.md)

**Run it**

- [Deployment](docs/deployment.md): a server, its drivers and their collectors
- [Configuration](docs/configuration.md): every setting

**Change it**

- [Development](docs/development.md): getting started, running from source and tests
- [Patterns](docs/patterns.md): the rules for code, comments and docs
- [Collector](docs/collector.md): when a collector records, for every simulator
- [RaceRoom](docs/raceroom.md): its shared memory, and how the game behaves
- [Design](docs/design.md) and [Frontend](docs/frontend.md): how the pages look, and how they are built
- [Web](web/README.md): how the dashboard is put together
- [Race simulator](docs/race-simulator.md): races without the game

## Licence

[MIT](LICENSE). The structs in `src/RaceIntelligence.Connectors.RaceRoom/Interop/` are an independent C# port of the
layout published in [r3e-api](https://github.com/kwstudios-sweden/r3e-api).
