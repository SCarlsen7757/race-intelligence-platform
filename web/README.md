# Web

The dashboard, the admin portal and the landing page, as npm workspaces with one lockfile. To run them, see
[Development](../docs/development.md#only-the-dashboard-against-a-server).

| Folder            | Holds                                                                            |
| ----------------- | -------------------------------------------------------------------------------- |
| `packages/shared` | Code shared by all dashboards. Never imports an app                              |
| `apps/raceroom`   | RaceRoom's dashboard, a [TanStack Start](https://tanstack.com/start) app on Node |
| `apps/admin`      | The admin portal, which the identity service serves                              |
| `apps/home`       | The landing page, which the gateway serves                                       |

## Where things are

```
packages/shared/src/
  live/        the connection to the hub, and the store of the session
  race/        the Race screen: timing, gaps, pit stops, the Circle of Doom
  layout/      tabs and panes
  compare/     two laps on top of each other
  stored/      a stored session: race, pace and car
  lap/         what a lap is made of
  sessions/    the list of live and stored sessions
  history/     the read API
  replay/      starting and controlling a replay
  guide/       the pages of the guide
  sim/         SimBase and SimDefinition: what an app says about its game
  ui/          tokens, base styles and small components
apps/raceroom/app/
  routes/      the pages
  sim.ts       RaceRoom's SimDefinition
  race/ car/   its own charts
  laps/        its laps, channels and sets of traces
  telemetry/   its store, its messages and the generated channel types
```

## Addresses

Each dashboard uses its game's path, e.g. `/raceroom/`. The portal uses `/admin/`. Both send requests to the address
they were loaded from. The gateway forwards them on a server, and Vite in development:

| Page      | Path                                           | In development |
| --------- | ---------------------------------------------- | -------------- |
| Dashboard | `/live/`, the hub                              | `HUB_URL`      |
| Dashboard | `/raceroom/api/`, the read API                 | `READ_URL`     |
| Portal    | `/admin/api` and `/sims`, the identity service | `IDENTITY_URL` |

Use `here` from `packages/shared/src/config/here.ts` for URLs below the app's own path that bypass the router, such as
those for `fetch`. The hub is not below it.

## Charts

Every chart is an entry in a list:

|                | Live                                       | Stored                 |
| -------------- | ------------------------------------------ | ---------------------- |
| For every game | `race/charts.tsx`                          | `stored/charts.tsx`    |
| RaceRoom's own | `race/raceScreen.tsx` and `car/charts.tsx` | `car/storedCharts.tsx` |

Each entry specifies a name, subject, minimum size, reasons for missing data and guide text. Add an entry to make the
chart available under Edit and in the guide. Never change chart ids. Saved layouts depend on them.

A chart's guide page is `live-<id>` or `stored-<id>`. A chart that is one row or number of another names that one's page
in `guide`.

Histograms and Scatter have lists of their own, `sim.laps.distributions` and `sim.laps.relations`. They, Laps and
Corners are fixed tabs, which can only be moved.

Choose by update frequency:

| The data                       | Draw with                                      |
| ------------------------------ | ---------------------------------------------- |
| Changes every frame            | `useMovingCanvas`, from an animation loop      |
| Changes once a second or a lap | React, `TrendCanvas` for lines, or `useCanvas` |

## Live data

The Race screen uses the timing of all cars. Anything about the car itself, such as pedals, fuel, tyres and damage,
requires the driver's collector, which sends two types of frame:

| Frame  | How often                           | Has                                                               |
| ------ | ----------------------------------- | ----------------------------------------------------------------- |
| `Fast` | As often as the game is read, 60 Hz | Pedals, steering, speed, gear, RPM, fuel, brake pressure, assists |
| `Slow` | Once a second by default            | The whole sample, the temperature ranges and the clock            |

The app and `RaceRoomLiveProjection` must agree on frame contents. `RaceRoomLiveProjectionTests` caps the fast frame
size.

- `RaceTracker` works out where each car is from every timing update: by distance until it has seen a whole lap, and
  then by time.
- `rejoin` predicts the position after a stop using the loss measured by `stopLoss` or entered by the engineer.

## Comparing laps

`compare/LapLoader.ts` loads the laps, and the two that are shown first. Load only what a tab needs: Corners needs the
timing (`LapTiming`) and Laps the traces (`LapTrace`). `useTraceSet` adds the channels of a set that isn't the standard
one, and `useLapSamples` loads the samples for Histograms and Scatter. A lap is read with the ones next to it, for the
values at the start and finish line.

- **Laps** draws sets of traces. RaceRoom's are in `laps/traceSets.ts`.
- **Corners** times each lap between points from `SimLaps.corners`.
- **Histograms and Scatter** use recorded samples because resampling at equal intervals would lose peaks.
  `compare/lapRange.ts` selects laps for a stint or the whole session.
- **The track map** uses a lap selected by the read API, possibly from another session.
- **Histogram and scatter selections** store values instead of track positions so they apply to any lap.

## Layouts

Built-in and custom tabs use the same format. `TabStore` keeps the changed ones in `localStorage`, one key for each tab.
A layout file looks like this:

```json
{
  "version": 1,
  "screen": "raceroom/live",
  "tabs": [
    {
      "name": "Fuel",
      "pane": {
        "split": "row",
        "parts": [
          { "size": 1, "pane": { "chart": "timing" } },
          { "size": 2, "pane": { "chart": "engine", "show": ["water", "turbo"] } }
        ]
      }
    }
  ]
}
```

`layout/layoutText.ts` describes the format to an AI. `layout/readLayout.ts` parses the reply.
