# Development

## What you need

| | For |
|---|---|
| The .NET SDK in `global.json` | Everything |
| Docker | The database, and the tests that use it |
| Node 26 | The dashboard |
| Windows and RaceRoom | Real telemetry. The [race simulator](race-simulator.md) replaces both |
| Python and [graphify](#the-knowledge-graph) | The knowledge graph. Optional |

## Run everything

```powershell
dotnet run --project src/RaceIntelligence.AppHost
```

This starts the database, all services, the dashboard and a collector. The Aspire dashboard links to them. Aspire
generates all passwords and keys on first use and keeps the database between runs.

- **The admin portal** is the `admin` resource. On your first visit, enter the setup code from the `identity-api` log.
- **The database** uses port 55432 and username `postgres`.
- **The generated values** are in Aspire's secrets file, such as `postgres-password` and `collector-key`:

```powershell
Get-Content ~/.aspire/secrets/0c7d49b7-54f9-428f-a25c-80816c22e7df/Development.json
```

If you forget your portal password, run this to reset it:

```powershell
$env:ConnectionStrings__identity = "Host=localhost;Port=55432;Database=identity;Username=postgres;Password=<password>"
dotnet run --project src/RaceIntelligence.Identity.Api -- reset-password <name>
```

## Run one part

### Only the collector, against a server

Put `appsettings.json` from the [admin portal](deployment.md#add-drivers) in `src/RaceIntelligence.Collector.RaceRoom`.
Git ignores it.

```powershell
dotnet run --project src/RaceIntelligence.Collector.RaceRoom
```

The log shows the connection state: `Disconnected`, `WaitingForSimulator`, `Connected`, `InSession`. Stop with Ctrl+C.
Closing the window risks losing pending uploads.

### Only the dashboard, against a server

```powershell
cd web
npm install
cd apps/raceroom
$env:HUB_URL = "http://home-server:8080"
$env:READ_URL = "http://home-server:8080/raceroom"
npm run dev
```

Open <http://localhost:3000/raceroom/>. Both URLs default to local services.

### One service

Start AppHost to create the database. Stop the service in Aspire, then run it separately:

```powershell
$env:ConnectionStrings__raceintel = "Host=localhost;Port=55432;Database=raceintel;Username=postgres;Password=<password>"
dotnet run --project src/RaceIntelligence.Ingest.RaceRoom --launch-profile https
```

The ingest API and hub also need the identity service. Stop that in Aspire too, set `ConnectionStrings__identity` as
above and run it. Services started this way share fixed development keys. The collector key is
`dev-local-only-collector-key`.

```powershell
dotnet run --project src/RaceIntelligence.Identity.Api
```

## Test

```powershell
dotnet test --solution RaceIntelligence.slnx --max-parallel-test-modules 1
```

Run one module at a time as several start containers. Without Docker, those tests are skipped.
`RaceIntelligence.Connectors.RaceRoom.Tests` needs Windows, and RaceRoom must be closed.

In `web/`:

| Command | |
|---|---|
| `npm test` | Tests |
| `npm run typecheck` | Types |
| `npm run lint` | ESLint and Prettier. `npm run format` fixes the formatting |

## Common changes

### Add a channel

1. Add it to `channels/raceroom-telemetry.channels` and map it in `R3ETelemetryMapper`.
2. In `web/`, run `npm run channels`.
3. [Change the database](#change-the-database).

### Add an endpoint

Make a folder in the service's `Features/`, and one with the same name in its tests. See
[Patterns](patterns.md#one-folder-per-endpoint).

### Add a chart

Register the chart in `web/packages/shared/src/race/charts.tsx` or `stored/charts.tsx` for all games, or in
`web/apps/raceroom/app/car/` for RaceRoom. This also generates its guide page. See [Web](../web/README.md#charts).

### Add a page

Add a file to `web/apps/raceroom/app/routes/`, and commit the new `routeTree.gen.ts`.

### Change the database

Until the first release, each database has one migration to create its tables. Regenerate it when they change:

1. Copy the `migrationBuilder.Sql` call at the end of `Up`. EF won't regenerate it.
2. Delete the `Migrations` folder, and run:

   ```powershell
   dotnet tool restore
   dotnet ef migrations add InitialCreate --project src/RaceIntelligence.Persistence.RaceRoom
   ```

3. Put the SQL back at the end of `Up`.
4. Generate and commit the schema with the migration:

   ```powershell
   dotnet ef migrations script --project src/RaceIntelligence.Persistence.RaceRoom --output src/RaceIntelligence.Persistence.RaceRoom/schema.sql
   ```

For identity, use `src/RaceIntelligence.Identity` in both commands. There is no custom SQL.

State in the pull request that existing databases must be [wiped](deployment.md#start-again-with-empty-databases).

### Add a setting

Add it to the service's options class with a default and a limit, and to [Configuration](configuration.md).

### Add a destination for the collector

Write a plugin: one class that registers its options, its observer and its services. Add it to the list in the
collector's `Program.cs`. See [Patterns](patterns.md#a-plugin-is-its-registrations).

### Add a simulator

Add a connector, a channel list, a database, ingest, read and replay programs, a dashboard app, routes in
`deploy/gateway/games/` and a Compose file. Read [Collector](collector.md#a-new-simulator) first. The shared code should
not have to change.

## Tooling notes

- **TypeScript is installed twice.** `typescript` stays at 6 because `typescript-eslint` can't use 7
  ([issue](https://github.com/typescript-eslint/typescript-eslint/issues/10940)). `typescript-compiler` is version 7,
  and `npm run typecheck` uses it. Once resolved, keep only `typescript`, change every `typecheck` script to
  `tsc --noEmit` and remove the `ignore` entry in `.github/dependabot.yml`.
- **`npm start` runs `server.mjs`**, because the output of `vite build` doesn't listen on a port by itself.

## The knowledge graph

[graphify](https://github.com/Graphify-Labs/graphify) builds a code graph that AI agents can query instead of searching
files. It is optional.

```powershell
uv tool install "graphifyy[sql]"
python tools/update-graph.py
```

Use the script instead of `graphify update` to link entity classes to their tables. The Git hooks in `.githooks/` run it
after each commit and checkout, and the first build turns them on. Set `GRAPHIFY_SKIP_HOOK=1` to skip them.
