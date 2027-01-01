# Race simulator

The simulator runs a race through the real collector without Windows or RaceRoom. To watch without building anything,
use the [demo server](deployment.md#a-demo-server).

```powershell
$env:Collector__Live__BaseUrl = "http://home-server:8080/"
$env:Collector__Live__ApiKey  = "<a key from the admin portal>"
dotnet run --project tools/RaceIntelligence.Simulator.RaceRoom -- --minutes 15 --cars "Hypercar=8,GTR3=20" --drive GTR3
```

Races are live only. `--ingest` also saves them, and needs `Collector__Ingest__BaseUrl` and `Collector__Ingest__ApiKey`.

| Setting | Default | |
|---|---|---|
| `--minutes` | 15 | Race length. In a weekend, practice and qualifying each take half as long |
| `--speed` | 1 | 4 quadruples speed with the same sample count. `Endless` needs 1 |
| `--seed` | random | Reuse the printed seed to repeat the race |
| `--scenario` | `Random` | `Demo` repeats a fixed race that tests every screen feature |
| `--cars` | `Hypercar=8,DPi=6,GTR3=7,DTM24=3,DTM25=3,DTM26=3` | Cars per class. 1 to 60 in total |
| `--drive` | the middle of the field | The car that sends telemetry: a class (`DPi`), one of its cars (`DPi:3`) or a model (`"Porsche 963"`) |
| `--session` | `Race` | Also `Practice`, `Qualify`, `Warmup`, `Weekend` (practice, qualifying, race) or `Endless` (repeated weekends) |
| `--track` | `Knutstorp` | Also `Brands Hatch` or `Monza` |
| `--start` | now | A time such as `2026-12-24T20:00:00Z` |
| `--server` | 1 | 1 to 9. Each server runs a separate race on the same track |
| `--clock` | 60 | What the game's clock shows at the start |

**Two drivers in one race:** reuse `--start` and `--seed` for both runs. Change `--drive`.

## Filling a database

`fill` saves past weekends with practice, qualifying and a race.

```powershell
$env:Collector__Ingest__BaseUrl = "http://localhost:<port of the ingest API>/"
$env:Collector__Ingest__ApiKey  = "<the collector key>"
dotnet run --project tools/RaceIntelligence.Simulator.RaceRoom -- fill --weekends 3 --drivers 3
```

With AppHost, use its [generated key](development.md#run-everything). The defaults (3 weekends, 3 drivers and 20-minute
races) use about 1.4 GB. If interrupted, rerun the command. It produces the same sessions each time. After a change to
the simulator, start with an empty database.

**Never mix simulated and real sessions.** They look alike and you cannot delete them. The ingest API therefore refuses
them unless `Ingest:AllowSimulated` is on, as it is in AppHost and on the demo server.

## How real it is

The simulation is suitable only for testing the screens. Cars overtake, make mistakes, stop, spin and retire. There is
no contact and no slipstream. Cars, liveries and tracks use RaceRoom ids. Cars omit data for features they lack.
`RealismTests` compares simulated driving with real race data.
