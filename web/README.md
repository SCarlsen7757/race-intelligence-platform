# Race Intelligence web

The frontends, as npm workspaces with one lockfile: `packages/shared` for what every game's dashboard
has in common, and in `apps/` one app per game, the admin portal and the landing page. RaceRoom is the only game so far.

# The dashboard

The race engineer's view: the session list, the **Race** screen for a live session or a replay,
**Compare** for stored laps, and a guide. How the screens look and why is in
[docs/design.md](../docs/design.md), and how pages are built in [docs/frontend.md](../docs/frontend.md).

A [TanStack Start](https://tanstack.com/start) app on Node.

```powershell
npm install          # in web/
cd apps/raceroom
npm run dev          # http://localhost:3000/raceroom/
```

All commands, and in which folder they work, are in
[docs/development.md](../docs/development.md#working-on-it).

Use `npm run typecheck` or `npm run build` to run TypeScript 7. Both use the `typescript-compiler`
alias explicitly because both installed versions provide a `tsc` binary. The `typescript` package
stays on version 6 for type-aware linting until `typescript-eslint` supports version 7. At that
point, upgrade `typescript`, remove the alias and switch every typecheck script, of the workspaces and of the root, to `tsc --noEmit`.

## Its place on the server

A dashboard is always below the key of its game, `/raceroom/`, and the admin portal is below `/admin/`, so that they can
share one address. They are set in `apps/raceroom/base.ts`, and in `apps/admin/vite.config.ts` and the identity
service's `Portal.cs`. The router and the files follow it by themselves. An address
that goes round the router, such as one for `fetch` or a new tab, is made with `here` in
`packages/shared/src/config/here.ts`.

It knows no address of its own. The page asks the one it came from for everything: `/live/` is the hub, and `api/` below
the dashboard is the read API of its game. On a server the gateway passes those on, and under `npm run dev` Vite does, to
`HUB_URL` and `READ_URL`. Their defaults are the `http` launch profiles.

## Layout

```
packages/shared/src/
  live/        socket, session store and messages
  race/        the Race screen: gaps, stop loss, the place after a stop, the Circle of Doom
  layout/      tabs and panes: arranging charts, and keeping it in the browser
  compare/     two laps against each other
  stored/      a stored session: its tabs, and the race and pace of every car
  lap/         what a lap is made of, and where the time went
  sessions/    the list of live and stored sessions
  history/     reading stored sessions
  replay/      starting and controlling a replay
  guide/       what every chart and word on the screens means
  sim/         SimBase and SimDefinition, what an app tells the shared code about its game
apps/raceroom/app/
  routes/      the URL surface below /raceroom: /, /rooms/$roomId (Race), /sessions/$sessionId (stored) and /guide/$page
  sim.ts       RaceRoom's SimDefinition, and simBase.ts what the list of sessions needs of it
  race/ car/   its own charts for a live session
  laps/        the laps it records and reads, and their channels
  telemetry/   its store, its messages and the generated channel types
apps/admin/    the admin portal, which the identity service serves
apps/home/     the landing page with the simulators, which the gateway serves
```

**`packages/shared` holds only what shared code itself reads**, and never names a game. ESLint refuses
an import from it into an app. An app's store extends `LiveStore` and reads the car frames there.

## The Race screen

Everything on it comes from the timing, which covers every car in the session, except for the lap in
progress, the fuel and the tyres. Those need the driver to run a collector, and are left out for a
driver who does not.

- `RaceTracker` turns ten timing updates a second into where every car is, by time and not by metres.
- `rejoin` works out the place after a stop, from the time that `stopLoss` has measured or that the
  engineer has typed. Without either there is no answer.
- RaceRoom's app records whole laps in `laps/LapRecorder.ts`, and `race/raceScreen.tsx` adds what only
  RaceRoom reports.

## Charts, tabs and panes

A live session is a row of tabs, and a tab is a screen split into panes with a chart in each. The
address names the session and the tab, and the chosen driver belongs to the session, so every chart is
about the same one.

A stored session has tabs of its own. Laps, Corners, Histograms and Scatter are `fixed`: they can be moved in
the row and nothing else. The others can be changed as on the live screens. Their charts are in
`stored/charts.tsx` and in what the app gives as `SimDefinition.stored`, RaceRoom's in `car/storedCharts.tsx`,
and a tab can have some of both. So the car is loaded when a chart of it is in the tab, whichever tab that is. The
timing is always loaded, because it also says who can be chosen. A chart whose data is not there says why in its
pane. When a whole tab cannot be shown for one reason, it is said once, but not in Edit.

The read service sends the whole session in about 2,000 steps, and `StoredCar`
feeds them to the same `CarHistory` as on the live screens, so stops are found in one way only. The live
and the stored charts read the car from `CarView`. In a stored session the lines have all of the session,
and the numbers are from the end of the chosen lap.

On Laps, two laps are compared under a set of traces. Every lap of the session is loaded with a few
channels, for the lap times and the losses. A set names the channels of its own, and those are only loaded
for the two laps on screen. RaceRoom's sets are in `laps/traceSets.ts`.

The track map beside them is `SimLaps.map`. The read service says which lap to draw the circuit from, also
one from another session on the same layout, and that lap is read like any other. RaceRoom's positions are
in `laps/circuitMap.ts`. What is pointed at is in a `Cursor`, so that moving it only draws the cursor again.

Corners uses the same laps, which are loaded once for both tabs. It times every lap from one place in
`SimLaps.corners` to the next, in `compare/cornerTimes.ts`.

Histograms counts the same traces: how much of the time each value came, on two laps or one part of them.
Its charts are `SimLaps.distributions`, and `compare/SampledView.tsx` loads the channels of those on
screen. It counts the samples as they were recorded, because the evenly spaced places of the other tabs
would take the peaks off.

Scatter draws one value against another from the same samples. Its charts are `SimLaps.relations`. The dots
are only of the lap, and each lap has one line, because two laps of dots cannot be told apart. Where the values are
on several lines at once, such as one for each gear, `line` is `none`. Then only the dots of the lap are drawn.

Both can also be about many laps, which `over` in the address says: the stint of each lap, or all of them.
`compare/lapRange.ts` finds the laps with the stints of `stored/raceReport.ts`, and asks for about 20,000 samples of
them. Each lap is read by itself, because it has a beginning and an end, and `joinReadings` makes them one. Then nothing
can be marked, because the marks are places on one lap.

`settings` in the address belongs to the charts that an app adds to a stored session. Shared code only passes it on,
and the app reads it. RaceRoom has the fuel cost of its Stint pace chart there.

What is marked in one of those charts is in the address as a chart and its values, and not as places, so
that it can be found on any lap. `compare/moments.ts` finds it, `useMoments` loads what that takes, and
`Marking` is the layer over a chart that it is marked with. It is not in the same context as the samples,
so that marking counts nothing again. The choices under When are `SimLaps.conditions`.

Export CSV on those three tabs loads the two laps again and writes the samples as they were recorded, with
the rows or series on screen as columns, after the start of the session, the driver's name and
their id in the simulator.
`compare/lapsCsv.ts` makes the file.

Shared charts for a live session are in `race/charts.tsx`, and RaceRoom's own in `race/raceScreen.tsx` and
`car/charts.tsx`. An entry has a name, a subject, the least size it can be read in, why it has nothing to
show when it hasn't, and what the guide says about it. To add a chart, add an entry. It is then in
the list under Edit, and has a page in the guide.

The guide has a page for each subject, at `/raceroom/guide/<id>`. `guide/pages.tsx` puts them together: a chart's page
comes from its entry, and is `live-<chart>` or `stored-<chart>` because both kinds of session have charts with
the same id. An entry that is one row or number of another chart names that one's page in `guide`.

An entry with `parts` lets people choose what is in it. The choice is saved on the pane, as in
`{ "chart": "engine", "show": ["water", "turbo"] }`, and is absent for a chart as it was made. An id is
saved in layouts, so it never changes.

The ready-made tabs have the same form as those an engineer makes. `TabStore` keeps the changed ones in
`localStorage`, one key per tab, so that two windows can change different ones.

A layout file is what an AI is asked to write too. `layout/layoutText.ts` makes both from the list of charts,
and `layout/readLayout.ts` reads them:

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

How a chart draws depends on how fast its data moves:

| The data                       | How it draws                                         |
| ------------------------------ | ---------------------------------------------------- |
| changes with every frame       | `useMovingCanvas`, from an animation loop            |
| changes once a second or a lap | plain React, `TrendCanvas` for lines, or `useCanvas` |

## The rates

**The focus stream never goes through React state.** The socket writes into the store's plain
fields, and charts read them from `requestAnimationFrame` loops. A `setState` per focus frame would mean a render cycle sixty times a second, which drops frames on a
laptop well before it does on a desktop.

`telemetry/store.test.ts` pins that rule directly, and it is the one to keep passing.

**The page is drawn again only when the last drawing is on the screen.** The timing comes ten times a second, and a slow
device can need longer than that to draw it. The store takes every message in at once. It tells React about the timing,
the slow frames and the laps with `emitSoon`, which waits for the frame, and then until the messages that came meanwhile are
read, so what is drawn is the newest. With `emit`, for the connection, errors and rooms, React hears it at once. So it does
when another car has telemetry, because the hub only sends that after the page has asked. A hidden tab has no frames:
there the page is drawn once a second, and again when it is shown. How old the timing is goes by when it came, and not by
when it was drawn.

A followed car sends one `carFrame` message at two rates. The hub passes its `payload` on without
reading it, so what is inside is an agreement between the RaceRoom collector
(`RaceRoomLiveProjection`) and this app:

| Rate   | How often           | Carries                                                                                          |
| ------ | ------------------- | ------------------------------------------------------------------------------------------------ |
| `Fast` | collector poll rate | pedals, steering, speed, gear, RPM, fuel, brake pressure, assists                                |
| `Slow` | ~1 Hz               | the whole sample (tyres, damage, brakes, engine, flags, DRS and so on) and the operating windows |

Brake pressure is on the fast frame because a braking event lasts about a second, and at 1 Hz that is one or two samples of the thing being asked about.

`RaceRoomLiveProjectionTests` limits the fast frame's size, because a field added there is multiplied
by sixty and again by the audience.

A value the simulator did not report is left out of the payload. The connector has already turned
RaceRoom's `-1` into that, so there is no sentinel left to mistake for a reading.
