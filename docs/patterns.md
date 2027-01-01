# Patterns

Rules for code, comments and docs, with examples. Read the relevant section. To do something differently, change this
page in the same pull request.

**Checked by** lists automated checks. Otherwise, rely on review.

[Decisions](decisions.md) covers major decisions. See [Design](design.md) for appearance and [Frontend](frontend.md) for
implementation.

---

## Versioning

**No backward compatibility before v1.0.0.** Nothing is released, and every process is built from the same commit.

- Change messages, tables and settings in place, including MessagePack field numbers. Don't add code for older versions.
- `LiveSchemaVersion.Current` and `SchemaVersion.Current` stay at 1. Keep the checks for future versions. They can't
  detect a process from an older build, as both sides say 1, so restart everything after changing a message.
- Each database has one migration. Regenerate it and wipe the database. See
  [Change the database](development.md#change-the-database).
- **Dashboard layout files are the exception.** They have a version because people keep and share them.

This ends with the tag `v1.0.0`.

## Comments

**A comment states a local fact that the code can't show:** a unit, a special value, a concurrency hazard, or a quirk of
another system. Normally one or two lines.

- Rules, design decisions, rejected alternatives and evidence belong in `docs/`.
- A `<summary>` is one sentence. Omit it if the name suffices.
- Leave history to Git.
- The build checks that `<see cref="..."/>` resolves.

## Docs

- **Say who or what does something.** Not "It knows no address of its own", but "The dashboard uses the address it was
  loaded from."
- **Use the normal technical word.** Not "A refusal says what to do", but "Error responses explain how to fix the
  problem."
- **Don't explain common knowledge.** Give a reason only when it changes what the reader does.
- **Give each fact one home**, and link to it.
- **Write about what exists**, in the present tense. Plans are in the [roadmap](roadmap.md).
- **Use British English**: tyre, colour, analyse.

## Names and style

The namespace follows the project name and folder path. No project sets `RootNamespace`. Only the extension methods in
`ServiceDefaults` are in the framework's namespace. `.editorconfig` and Prettier decide the style, and the build checks
it.

---

## Where does it go?

| It is | Put it in |
|---|---|
| A common session feature, such as a lap or position | A shared project, or `web/packages/shared` |
| Something that only one game reports | A project or app with the game in its name |
| Used by two endpoints of one service | `Shared/` in that service |
| Sent from one process to another | A contracts project, or `Core` when that record has the same shape |
| An interface for storage that shared endpoints use | `Core.Storage` |
| What every service needs, such as logging and health checks | `ServiceDefaults` |
| A rule about the code | A test in `RaceIntelligence.Architecture.Tests`, or a lint rule |

In the web:

| It is | Keep it in |
|---|---|
| A choice that somebody may want to share | The address |
| Live data, or the layout of a screen | A store outside React |
| State local to an open component | `useState` |
| What every chart on a screen needs | The screen's context |
| A value that changes every frame | A plain field of the store |

---

## Projects

### Shared code contains only what it reads
Shared projects handle sessions, laps, drivers and timing. They carry a game's data as a type parameter or as JSON that
they don't read. Never add speed, pedals, fuel or tyres to a shared type, not even as an optional field.
- **Example:** `src/RaceIntelligence.RaceRoom.Telemetry/RaceRoomDetails.cs`
- **More:** [the decision](decisions.md#shared-code-contains-only-what-it-reads)
- **Checked by:** `FeatureBoundaryTests`, and ESLint for the web

### Endpoints in a library, one program per game
`Read.Api` and `Ingest.Api` define endpoints. A host such as `Read.RaceRoom` selects the game's types and database and
runs the API.
- **Example:** `src/RaceIntelligence.Read.RaceRoom/Program.cs`
- **Not for:** a service without a game, such as `Identity.Api`

### Storage behind interfaces, when shared code uses it
Shared endpoints use the interfaces in `Core.Storage`, which take and return plain records.
- **Example:** `src/RaceIntelligence.Core/Storage/ITelemetryWriter.cs`
- **Not for:** storage that only one service uses. One caller and one implementation rarely need an interface
- **Checked by:** `Shared_projects_know_no_database`

---

## Backend

### One folder per endpoint
`Features/<UseCase>/<UseCase>Endpoint.cs` has the route, the handler and the types that only it uses. The service's
registration class calls its `Map<UseCase>()` once. Features don't import each other. The tests have a folder with the
same name.
- **Example:** `src/RaceIntelligence.Read.Api/Features/ListSessions/ListSessionsEndpoint.cs`
- **Checked by:** `FeatureBoundaryTests`

### Set access per route group
Collectors use a key, administrators log in and services use a service key. The route group protects new endpoints
automatically.
- **Example:** `src/RaceIntelligence.Identity.Api/IdentityFeatures.cs`
- **Checked by:** `AccessTests`

### A union for several outcomes
A method with three or more expected outcomes returns a C# union. Use a switch **expression** without a default so the
compiler flags missing cases.
- **Example:** `src/RaceIntelligence.Ingest.Api/Features/CreateRecording/CreateRecordingEndpoint.cs`
- **Not for:** two outcomes, or a bug in our code, which throws
- **Checked by:** the compiler (CS8509)

### Error responses explain how to fix the problem
Each error is an RFC 9457 problem with a message the collector and pages can display unchanged.
- **Example:** `src/RaceIntelligence.Ingest.Api/Shared/ProblemResults.cs`
- **Not for:** WebSockets, which close with a status and a reason

### Settings are checked at the start
Use `ValidateOnStart` on options classes. Name the setting in each error.
- **Example:** `src/RaceIntelligence.Identity.Client/CollectorKeysRegistration.cs`
- **Checked by:** `CodePatternTests`

### Send the record from `Core` when it fits
Define a separate type only if the message deliberately omits or represents data differently.
- **Example:** `src/RaceIntelligence.Core/Storage/SessionTiming.cs`, and `RecordingCreateRequest` for a separate type

### "Can't ask" is not "no"
If the identity service is unreachable, previously accepted keys stay valid. For unknown keys, return "try again", never
"wrong key".
- **Example:** `src/RaceIntelligence.Identity.Client/CollectorKeys.cs`

### Unknown is null, never zero
What the game didn't report is null in C# and in the database, and a dash on a page. JSON leaves the property out, but
an array has a null to keep the others in place. In arrays of numbers in the browser it is `NaN`. Zero is a real value.
- **Example:** `src/RaceIntelligence.Core/Sessions/DriverStanding.cs`
- **Not for:** an enum with its own `Unavailable`

### Time comes from a TimeProvider
Use it to read the time and to wait, as in `Task.Delay`, so that tests can advance the clock.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LiveObserver.cs`
- **Not for:** tools that run once, and a repository that only stores the time
- **Checked by:** `CodePatternTests`

---

## Reading and writing data

### Entity Framework first, SQL where it is clearly better
SQL is for bulk data, upserts, and columns chosen at run time. Values are always parameters, and column names only come
from the generated list of channels.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/TelemetryReadRepository.cs`

### Everything can be sent twice
If a response is lost, the collector resends the batch without duplicating rows. Use binary `COPY` to load a temporary
table, then `INSERT ... ON CONFLICT`.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Bulk/NpgsqlTelemetryWriter.cs`

### Find or add with the unique index
Use `INSERT ... ON CONFLICT`, so that two uploads can't add the same car. Write rows in id order and tables in a fixed
order to avoid deadlocks.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/ContentRepository.cs`

### Lock first, then read
1. Lock the track and session type. Writers share this lock. A merge takes it alone, and no other.
2. Read which session the recording belongs to. Before the first lock, a merge could still change it.
3. Lock that session, and read what you need.

After committing the upload, look for a match without a lock, then check again under the lock.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/SessionLock.cs`
- **Not for:** reading, and creating a recording

### One snapshot per multi-query response
Run the queries in one `RepeatableRead` transaction without tracking to keep results consistent during writes.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/SessionReadRepository.cs`

### Browsers can cache large replies
Add `NotSentTwice()` to the endpoint. The `ETag` hashes the full response, saving bandwidth but no database work. Never
base the tag on a proxy such as the sample count or set a cache lifetime. Either can leave users with stale data.
- **Example:** `src/RaceIntelligence.Read.Api/Shared/SameAnswer.cs`
- **Checked by:** `KeptAnswersTests`

### Who saves changes?
Telemetry repositories commit their own changes. In `Identity`, repositories update the context and the endpoint saves
once. Don't mix the two in one project.
- **Example:** `src/RaceIntelligence.Identity/Repositories/PersonRepository.cs`

### Use a function to match recordings
A pure function decides whether two stored recordings, or two live views, are one session. If in doubt, keep them
separate.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/SessionJoin.cs`, and `SessionMatcher` for live
  views
- **Checked by:** `JoinedSessionTests`

---

## Collector

The rules for when it records are in [Collector](collector.md).

### One event stream for all observers
Observers run on the game polling loop. Return immediately and do the work in a separate service.
- **Example:** `src/RaceIntelligence.Collector/TelemetryCollectorService.cs`

### A plugin is its registrations
One class registers the options, observer and services only when the plugin is enabled.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LivePlugin.cs`

### Recording with a bounded FIFO queue and retries
When the queue fills, the collector drops, counts and logs samples. Waiting for space would also block the live view.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Ingest/Upload/TelemetryUploadService.cs`

### Live: the newest wins
A new message replaces an unsent one of the same kind: the timing, or the fast or slow frame of a car. The hub does the
same for each viewer, with a place for each driver.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LiveOutbox.cs`
- **Not for:** what must arrive, such as the start of a session or an error

### Wait longer after each failure
Double the delay up to a limit. Reset it only once the connection has **lasted**. Servers can reject connections just
after opening them.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LivePublishService.cs`

### Services stop in reverse order
The service that reads the game is registered last, so it stops first and the others can empty their queues. Never set
`ServicesStopConcurrently` here.
- **Example:** `src/RaceIntelligence.Collector/CollectorHost.cs`

### The game's memory stays in `Interop`
The structs match the field names and order in the game's header. Use our own types everywhere else.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/Interop/R3ESharedRaw.cs`
- **Checked by:** `R3ESharedRawLayoutTests`, on Windows

### Only the mapper knows about -1
`R3ETelemetryMapper` turns "not available" into null, **for each field**. A rule for all fields would delete real
values, such as -1.0 for full left lock. `RaceRoomDetails` keeps RaceRoom's own values, and `RecordingMapper` removes
the -1 when it stores them.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/R3ETelemetryMapper.cs`

### One small class per stateful check
Keep state between readings in a class that answers one question. Test it with synthetic readings.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/R3EPitLaneTracker.cs`

---

## Live hub

### Connections and the keeper meet only on the bus
Each hub has connections (`Features`, `Publishers`, `Viewers`). One hub has the keeper (`Rooms`). They exchange bytes
over `ILiveBus`, even in one process.
- **Example:** `src/RaceIntelligence.Web/Shared/Bus/ILiveBus.cs`
- **Checked by:** an architecture test

### Any message may get lost
Nothing waits for an answer. Messages are numbered. Hubs resend their collector lists every two seconds. The keeper
resends its full state when a hub detects a gap. New messages must tolerate loss or be part of that state.

If a hub has no record of a room, it asks the keeper before refusing the viewer.
- **Example:** `TakeList` in `src/RaceIntelligence.Web/Shared/Rooms/LiveRoomRegistry.cs`
- **Checked by:** `SeveralHubsTests`, which loses, repeats and delays messages

### Another hub can become the keeper at any time
Everything it needs is in `ToSaved` and comes back in `Restore`. Save essential changes, such as a new room, before
sending them.
- **Example:** `ToSaved` in `src/RaceIntelligence.Web/Shared/Rooms/LiveRoom.cs`
- **Not for:** data the next message repeats

### The keeper does one thing at a time
Each `LiveRoomRegistry` method locks the registry, updates a room and sends the change before unlocking. Sending never
waits. A room has no lock and sends nothing itself.
- **Example:** `src/RaceIntelligence.Web/Shared/Rooms/LiveRoomRegistry.cs`

### Locks are taken in one order
Collectors, keeper, rooms, copies, viewer. Never take an earlier one while holding a later one.

### Timing from one collector, as a whole
Mixing fields from two collectors can create a snapshot that never existed.
- **Example:** `src/RaceIntelligence.Web/Shared/Rooms/LiveRoom.cs`

### Pass on what you don't need to read
The game's data goes through the hub as the same bytes, so a new channel changes nothing there.
- **Example:** `src/RaceIntelligence.Web/Features/PublishTelemetry/LiveCarPayload.cs`

### One class per connection
It handles the connection with separate send and receive loops. It uses `ILiveSocket`, so tests need no network.
- **Example:** `src/RaceIntelligence.Web/Features/WatchSession/ViewerSession.cs`

### Which clock?
Compare messages from different computers by when the hub **received** them. Within one collector's session, use the
game's own time.

---

## Generated code

### Channels are declared once
Edit only `channels/raceroom-telemetry.channels`, and follow [Add a channel](development.md#add-a-channel).
- **Example:** `src/RaceIntelligence.RaceRoom.Channels.Generator/Emitters.cs`
- **Checked by:** the generator, `ChannelManifestTests` and CI

### Generated files in Git
`schema.sql`, `routeTree.gen.ts`, `channels.gen.ts` and `towerSnapshot.gen.json` are committed. Never edit them. CI or a
test fails when one is out of date.

### Check both versions of a contract match
The TypeScript types of the API and the hub are written by hand. A C# test compares the names of their fields.
- **Example:** `tests/RaceIntelligence.Web.Tests/Integration/LiveViewContractShapeTests.cs`

---

## Web

### The app describes its game
Each app has a `SimDefinition` with its charts, channels and calculations. Shared pages receive it and never import from
an app. `SimBase` lets the session list load without the charts.
- **Example:** `web/apps/raceroom/app/sim.ts` and `simBase.ts`
- **Checked by:** ESLint

### The address is the state
The URL stores the laps, selected section and tab so others can open the same view. During a drag, the component holds a
draft.
- **Example:** `web/packages/shared/src/compare/comparison.ts`
- **Not for:** the driver followed live

### Stores outside React, read in slices
Live data and layouts are in plain classes that replace objects and never change them. A component reads one part with
`useSyncExternalStore`.
- **Example:** `web/packages/shared/src/live/useLive.ts`

### Data at 60 frames a second never goes through React state
The socket writes to plain fields of the store. Charts read them in an animation loop and draw themselves.
- **Example:** `web/packages/shared/src/race/RecentRows.tsx`
- **Checked by:** `web/apps/raceroom/app/telemetry/store.test.ts`

### The route loads the page
A file in `app/routes` has the path, checks the address and loads the data. Declare `component` explicitly there so the
build puts the page in a separate file.

Use `lazy` only for pages. Anything else that fails to load takes the whole screen with it, so use `import()` and show
the error.
- **Example:** `web/apps/raceroom/app/routes/sessions.$sessionId.tsx`, and `useGuidePanel.tsx`
- **Checked by:** the sizes that `npm run build` prints

### Requests time out
`getJson` times out after a minute and the page offers a retry. Pass the `signal` to cancel requests on navigation. Use
low `priority` for speculative requests.
- **Example:** `web/packages/shared/src/compare/LapLoader.ts`

### The server says what a page may do
`headers.mjs` allows only our own scripts, the hub and the read API. Add any other address there. Test the build. The
development server ignores it.
- **Example:** `web/apps/raceroom/headers.mjs`, and `Portal.cs` for the admin portal
- **Checked by:** `headers.test.mjs` and `PortalTests.cs`

### A chart is data, a draw function and `useCanvas`
One function calculates values and another draws them. `useCanvas` handles size, sharpness and colours, and skips charts
that are out of sight.
- **Example:** `web/packages/shared/src/compare/drawHistogram.ts`
- **Not for:** a few shapes with individual pointer targets, which are SVG

### Charts are entries in a list
An entry has a name, a subject, a size, a component and its text for the guide. The layout and the guide are made from
the list.

- A chart is drawn only when its data is there. Otherwise `missing` or `Without` says why.
- `parts` lists what users can toggle. The chart receives the selected ids in `show`, validated and ordered.
- **Example:** `web/packages/shared/src/race/charts.tsx`

### The guide is data
A page is an object with sections and terms, so that it can be searched and a test can follow its links. Link with
`GuideLink`, which keeps the race on screen when the guide is open beside it.
- **Example:** `web/packages/shared/src/guide/pages.tsx`

### Calculations are functions, with the test beside them
Keep React out of them.
- **Example:** `web/packages/shared/src/compare/cornerTimes.ts`

### A layout is never changed in place
Each change creates a new tree. Save only differences from the default tabs.
- **Example:** `web/packages/shared/src/layout/pane.ts`

### Read a saved layout leniently and an imported one strictly
A saved layout may come from a newer version. Keep unknown items but skip them when drawing. On import, list each
problem and its location so the user can fix it.
- **Example:** `readPane` in `web/packages/shared/src/layout/pane.ts`, and `readLayout.ts` beside it

---

## Tests

### The real database
Tests for storage and APIs share one PostgreSQL container per project. Each test uses its own data.
- **Example:** `tests/RaceIntelligence.Persistence.RaceRoom.Tests/Support/PostgresFixture.cs`

### Names are sentences
They say what must be true, with underscores in C#.
- **Example:** `tests/RaceIntelligence.Web.Tests/Shared/Rooms/LiveRoomRegistryTests.cs`

### Fakes are written by hand
There is no mocking library. Shared fakes are in a `TestSupport` project. When the real class is cheap, use it.
- **Example:** `tests/RaceIntelligence.Collector.Tests/Support/RecordingObserver.cs`

### Wait for what you expect
Wait for a specific message or state with a timeout. Never rely on a fixed delay or message count. To test for absence,
send a later message that must arrive.
- **Example:** `tests/RaceIntelligence.Web.Tests/Support/FakeLiveSocket.cs`

### Every field gets a different value
Use distinct values in copy and send tests to expose swapped fields.
- **Example:** `tests/RaceIntelligence.Collector.Plugins.Ingest.Tests/TimingRecorderTests.cs`

### Web tests open the real page
They start the app with its router. A simulated race supplies live timing and expected results.
- **Example:** `web/packages/shared/src/race/RaceTracker.test.ts`

### A test must be able to fail
Break the code once, and see the test fail.

---

## Not everywhere yet

Remove each item once fixed.

- Most comments don't follow [the rule](#comments) yet.
- The kinds of live messages aren't closed records, and are handled in switch statements.
- The timing of a session is read in two transactions.
- `GapChart`, `Marking` and `TraceRows` draw inside the component.
