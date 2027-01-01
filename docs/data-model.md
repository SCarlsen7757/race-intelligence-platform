# Data model

The generated [`schema.sql`](../src/RaceIntelligence.Persistence.RaceRoom/schema.sql) lists RaceRoom's columns. The
identity service has [its own](../src/RaceIntelligence.Identity/schema.sql).

```
game_versions ──┐
                ├─► recordings ──► telemetry_samples, operating_windows, timing_snapshots ─► timing_cars
sessions ───────┘        │
   │                     └──► recording_entries ─┐
   └─► session_entries ◄─────────────────────────┘
          │
          ├─► laps
          └─► pit_visits
```

## Sessions and recordings

A **session** is what happened on the game server: the track, the kind of session and its rules. A **recording** is what
one driver's collector sent, with the versions of the game (if known), its API and the connector. See
[the decision](decisions.md#sessions-and-recordings).

- **Codes are RaceRoom's own**: `session_type`, `fuel_usage_rate` and `tyre_wear_rate` are not translated. For rates, 0
  means off and 1 to 4 are multipliers.
- **Don't compare fuel or tyre wear between sessions with different rates.**
- **`layout_length_meters`** stores the length reported at the time. Updates can change it.
- **`clock_ahead`** is the recording clock's lead over the session clock. Telemetry uses recording time. Add the offset
  to session time to compare it with telemetry.
- **`driver_mismatch`** flags a recording made with another account than those linked to the key's owner. It is false
  when no account is linked.
- **A session has no end of its own.** It ends with its last recording.

## Cars in a session

`session_entries` stores each car's driver, grid position and result. A driver who restarts from lap zero gets a new
row, so the driver id can't serve as the key.

Collectors number cars independently. `recording_entries` maps each number to a session entry.

## Laps and pit visits

`laps` has one row for each recorded lap of **every** car. Laps from before the first recording are missing.

- **Sector times are cumulative**, so the last one is the lap time.
- **The driver's own collector takes precedence** for lap time and validity. For other cars, the earliest recording
  takes precedence and later ones fill gaps.
- **`recording_id`** identifies the lap's recording, if any.
- **Stints are not stored.** New tyres or refuelling mark a new stint.

## Timing

`timing_snapshots` and `timing_cars` store the full field about twice a second for replays. `laps` stores values that
change once per lap. Each moment is stored once, even if several drivers record.

## Telemetry

`telemetry_samples` has one typed column for each channel in
[`raceroom-telemetry.channels`](../channels/raceroom-telemetry.channels). By far the largest table, it uses about 60 MB
per driver per half hour.

`operating_windows` stores optimal tyre and brake temperature ranges by compound.

## Drivers

`drivers` lists all session participants and their simulator ids. `driver_names` stores all their names. Pages show the
name from the latest session.

## Cars and tracks

`cars`, `car_classes`, `manufacturers`, `liveries`, `teams`, `tracks` and `track_layouts` use RaceRoom's numbers as ids.
At startup the ingest API populates them from the [list that RaceRoom publishes](raceroom.md#cars-and-tracks).

- **The API stores unlisted items without names.** Uploads still proceed.
- **Tracks get the name that the game reports.**
- **`listed_drivers`** stores names painted on cars, unrelated to player names.

## Missing values

Missing values are null, never 0.
