# Roadmap

These features are planned. The order is provisional.

The priorities are data first, machine learning second and AI third. Raw data is permanent. Derived results can be
replaced.

## Analysis

People interpret the charts today. We plan to automate this analysis:

- Laps affected by traffic, yellow flags or mistakes
- A model predicting fuel use and tyre wear over the next few laps
- Changes in track grip during a session

We keep every lap, even poor ones. Scoring laps later lets us apply better methods to past laps. We plan to store
results separately from telemetry, with the algorithm version used.

## Strategy

Analysis will inform pit stop and race simulations, tyre strategy and undercut and overcut predictions. We'll start with
simple calculations and no machine learning.

## Machine learning

With enough data, models could predict tyre wear, pit windows, fuel use and opponents' moves. Each model can be
retrained on recorded telemetry.

## AI race engineer

The AI explains strategy results in plain language. It performs no calculations.

> "Stay out for two more laps. The tyres are still good, and a stop now puts you behind slower traffic."

## More simulators

Assetto Corsa Competizione, iRacing, Automobilista 2, Le Mans Ultimate and rFactor 2 are candidates.
[Development](development.md#add-a-simulator) says what each one needs.

## Comparing simulators

Each simulator has its own database. For comparisons, a **translator** will read them all and build one analysis store
that we can recreate at any time. The [register of people](decisions.md#people-and-keys-have-their-own-database) already
links accounts across simulators. The rest is planned.

- The translator maps **codes** such as session types using a table per simulator. For unknown codes it returns null and
  warns instead of guessing.
- **Units** are seconds, metres, m/s, kPa, °C, litres and 0–1 for fractions.
- People match **tracks and cars** manually, as with drivers. Comparisons exclude unmatched entries.
- **Every row** records the translator version used.

We still need to choose PostgreSQL or Parquet and scheduled or on-demand runs.

## The platform

- Prebuilt images and a downloadable collector
- Deleting a session or a driver
