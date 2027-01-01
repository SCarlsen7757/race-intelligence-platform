# Rules for agents

The docs explain why. Before making a change, read the relevant page and update it in the same pull request.

| Before changing | Read |
|---|---|
| Any code | The relevant part of `docs/patterns.md` |
| A connector or recording criteria | `docs/collector.md` and `docs/raceroom.md` |
| A page or a stylesheet | `docs/design.md` and `docs/frontend.md` |
| Code organisation or a service | `docs/decisions.md` |
| Tables | `docs/development.md#change-the-database` |

## Versioning: no backward compatibility before v1.0.0

Nothing has been released. Every process is built from the same commit. This rule ends with a `v1.*.*` tag.

- Change messages, tables and settings **in place**, even MessagePack `Key(n)` and `Union(n)` numbers.
- Don't bump `LiveSchemaVersion.Current` or `SchemaVersion.Current`. Both stay at **1**. Keep the checks that use them.
- No migration shims, tolerant readers, `if (version < n)`, or fields kept for older payloads.
- No version history in comments or docs.
- Regenerate the one EF Core migration and recreate the database. Don't add a second one.
- The exception is **dashboard layout files**. They have a `version` because people keep and share them.

## Comments and docs

- A comment states a **local fact that the code can't show**: a unit, a special value, a concurrency hazard, a quirk of
  another system. Normally one or two lines.
- **Never put rules, design decisions, alternatives or evidence in a comment.** They go in `docs/`.
- Keep docs short. Omit common knowledge and history. Give each fact one home.

## Shared code and game code

- **Shared code contains only what it reads.** Never add speed, engine speed, pedals, fuel or tyres to a shared type,
  not even as an optional field. Shared code carries game data as a type parameter or as JSON it never reads.
- Telemetry channels, live payloads, tables, analysis of channels and dashboard panels belong to one game.
- Only AppHost and projects named for a game may reference it. `web/packages/shared` never imports from an app.
- A game's containers go in its own compose file, not in `compose.yml`.
- A game owns all of its storage code. Shared code uses the interfaces in `Core.Storage`, and never Entity Framework or
  Npgsql. Don't make a shared storage project before there is a second simulator.
- **Never record a replay, or a car that is only watched, as the player's.**
- Every project's namespace is its assembly name. Don't set `RootNamespace`.

## Generated files

- Add or rename a telemetry channel only in `channels/raceroom-telemetry.channels`, never in the output. Then follow
  `docs/development.md#add-a-channel`.
- After changing a migration, regenerate the schema in the same commit:
  `dotnet ef migrations script --project src/RaceIntelligence.Persistence.RaceRoom --output src/RaceIntelligence.Persistence.RaceRoom/schema.sql`
  or, for the registry:
  `dotnet ef migrations script --project src/RaceIntelligence.Identity --output src/RaceIntelligence.Identity/schema.sql`

## graphify

`graphify-out/` has a knowledge graph of the code. Git ignores it.

- If `graphify-out/graph.json` is missing, run `python tools/update-graph.py`. It needs no API key.
- For code questions, run `graphify query "<question>"` first. Use `graphify path "<A>" "<B>"` for relationships and
  `graphify explain "<concept>"` for a single concept.
- `graphify section "<heading>"` reads one section of the docs.
- Read `graphify-out/GRAPH_REPORT.md` only for broad reviews or if those commands fall short.
- After changing code, run `python tools/update-graph.py` instead of `graphify update`. The script also links entities
  to tables and fails if a table is missing from its `schema.sql`.
- Add each new simulator's database to `STORES` in that script and to the list in `.github/workflows/ci.yml`.
