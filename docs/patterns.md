# How we do things here

The patterns this project uses, why, and where to see a good example. Read the part you are about to
change. If you want to do it differently, change this page in the same pull request, so that there is
one answer.

What the platform is and why it is built this way is in [architecture.md](architecture.md), the look of
the pages in [design.md](design.md), how pages are built in [frontend.md](frontend.md), and decisions that are hard to turn back in
[decisions/](decisions/). This page is about the code.

**Checked by** says what finds a mistake. "Review" means that only a person does.

---

## Where does it go?

| It is | Put it in |
|---|---|
| A fact that every racing session has (track, lap, position, time) | A shared project, or `web/packages/shared` |
| Something only one game reports | A project or app with the game in its name |
| Needed by two endpoints of one service | `Shared/` in that service |
| Sent from one process to another | A contracts project, or `Core` when the record there has the same shape |
| An interface that shared endpoints read or write storage through | `Core.Storage` |
| Settings every service needs (logging, health, telemetry) | `ServiceDefaults` |
| A rule about the code itself | A test in `RaceIntelligence.Architecture.Tests`, or a lint rule |

In the web:

| It is | Keep it in |
|---|---|
| What somebody chose, and may want to share as a link | The address |
| Live data, or the layout of the screen | A store outside React |
| Something for one component, for as long as it is open | `useState` |
| What every chart of a screen needs | The context of that screen |
| A value that changes with every frame | A plain field of the store, drawn from an animation loop |

---

## Projects

### Shared code holds only what it reads
Shared projects know sessions, laps, drivers and standings. What one game reports is in projects with
that game's name, and shared code carries it as a type parameter or as JSON that it doesn't read. A
change in one game's data then never touches the hub, the shared endpoints or the shared pages.
- **Example:** `src/RaceIntelligence.RaceRoom.Telemetry/RaceRoomDetails.cs`
- **More:** [ADR 0004](decisions/0004-shared-code-and-per-game-services.md)
- **Checked by:** `FeatureBoundaryTests` for project references, ESLint for imports in the web

### Endpoints in a library, one thin host per game
`Read.Api` and `Ingest.Api` have the endpoints. A host such as `Read.RaceRoom` chooses the game's types,
its database and its settings, and starts them. What every host needs comes from `ServiceDefaults` and
isn't copied into `Program.cs`.
- **Example:** `src/RaceIntelligence.Read.RaceRoom/Program.cs`
- **Not for:** a service without a game, such as `Identity.Api`, which is one project
- **Checked by:** review

### Storage behind interfaces, when two sides need it
Shared endpoints reach a game's database through the interfaces in `Core.Storage`. They take and return
plain records, and know nothing of Entity Framework.
- **Example:** `src/RaceIntelligence.Core/Storage/ITelemetryWriter.cs`
- **Not for:** storage that one service uses (`PersonRepository`), or a game's own data that its own host
  reads. An interface with one user on each side is only one more file.
- **Checked by:** `Shared_projects_know_no_database`

### A game owns its storage code
Entities, tables, migrations and repositories are in the game's `Persistence` project, so a table can follow
what that game reports. When a second game comes, what turns out to be the same moves to a shared project.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom`
- **More:** [ADR 0008](decisions/0008-a-game-owns-its-storage-code.md)
- **Checked by:** `Shared_projects_know_no_database`

### Decision records
A decision that is hard to turn back is a numbered file in `docs/decisions`, with the reason and what was
not chosen. When a later one changes it, the older one says so at the top. For a small choice, a comment
beside the code is enough.

---

## Backend

### One folder per endpoint
`Features/<UseCase>/<UseCase>Endpoint.cs` has the route, the handler and the types only it uses. One
class per service puts the endpoints in groups. Features don't import each other.
- **Example:** `src/RaceIntelligence.Read.Api/Features/ListSessions/ListSessionsEndpoint.cs`
- **Not for:** middleware, sign-in and background work
- **Checked by:** `FeatureBoundaryTests`, which also wants a test folder with the same name

### The way in belongs to the group
A collector uses a key, an administrator a login, another service a service key. The rule is set on the
route group, so that a new endpoint in it is protected without anybody thinking of it.
- **Example:** `src/RaceIntelligence.Identity.Api/IdentityFeatures.cs`
- **Checked by:** `AccessTests`, which lists the few endpoints that are open on purpose

### A union for several outcomes
A method that can end in several expected ways, usually three or more, returns a C# union. The caller handles each in a switch
*expression* without a default arm, and the compiler finds a place that forgets a new one.
- **Example:** `src/RaceIntelligence.Ingest.Api/Features/CreateRecording/CreateRecordingEndpoint.cs`
- **Not for:** two outcomes, where a bool or null will do, or a mistake in our own code, which throws
- **Checked by:** the compiler (CS8509), for switch expressions only

### A refusal says what to do
Every answer that isn't a success is a problem (RFC 9457) with a title and a text somebody can act on,
because the collector and the pages show it as it is. The common ones are in each service's
`ProblemResults`. `UseProblemAnswers` gives the errors that ASP.NET Core answers itself a body as well.
- **Example:** `src/RaceIntelligence.Ingest.Api/Shared/ProblemResults.cs`
- **Not for:** the WebSockets, which close with a status and a reason
- **Checked by:** review

### Settings are checked at the start
A group of settings is an options class that is validated with `ValidateOnStart`. A wrong value stops the
program with a text that names the setting, and not in the middle of a race.
- **Example:** `src/RaceIntelligence.Identity.Client/CollectorKeysRegistration.cs`
- **Not for:** a single value that is read in one place and checked there
- **Checked by:** `CodePatternTests`

### A type for the wire, where the wire differs
When an upload or answer has exactly the shape of a record in `Core`, send that record, as the timing does.
A type of its own is for one that leaves something out on purpose or says it in another way, as
`RecordingCreateRequest` does: a client can't set what isn't in it.
- **Example:** `src/RaceIntelligence.Core/Storage/SessionTiming.cs`
- **Checked by:** review

### "Can't ask" is not "no"
The identity service's answer about a key is kept for a while. When the service can't be reached, a key that
was good stays good. For an unknown key it is a third answer, and the caller is told to try again. A short
outage must never look like a wrong key.
- **Example:** `src/RaceIntelligence.Identity.Client/CollectorKeys.cs`
- **Checked by:** the compiler, as the answers are a union

### Unknown is null, never zero
What the game didn't report is null in C#, in the database and in JSON, `NaN` in arrays of numbers in the
browser, and a dash on a page. JSON leaves it out. Zero is a real value, and a zero that means "unknown" makes averages and
charts wrong.
- **Example:** `src/RaceIntelligence.Core/Sessions/DriverStanding.cs`
- **Not for:** an enum with a member `Unavailable` of its own, such as the finish status
- **Checked by:** nullable types and TypeScript's `strict`, and review for the meaning

### Time comes from a TimeProvider
Code that needs the time or waits gets a `TimeProvider`, so tests can move the clock.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LiveObserver.cs`
- **Not for:** tools that run once, and a repository that only notes a time or limits one
- **Checked by:** `CodePatternTests`

---

## Reading and writing data

### EF Core first, SQL where it is clearly better
Queries are LINQ. SQL text is for bulk data, for columns that are chosen at run time and for upserts.
Values are always parameters, and names of columns only come from the generated list of channels.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/TelemetryReadRepository.cs`
- **Checked by:** review

### Everything can be sent again
Sending the same batch twice gives the same rows, because a collector that lost the answer can't know
whether the first try arrived. Samples go by binary `COPY` into a temporary table, and from there with
`INSERT ... ON CONFLICT`.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Bulk/NpgsqlTelemetryWriter.cs`
- **Checked by:** tests that send a batch twice

### Find or add, and the unique index decides
`INSERT ... ON CONFLICT`, so two uploads at the same moment can't make two of the same car, track or driver. Several rows go
in the order of their ids, and the tables in one fixed order, or two uploads can wait for each other forever.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/ContentRepository.cs`
- **Not for:** rows that must agree with each other. Take the session lock.

### Lock first, then read
There are two locks, always taken in this order. The one for the track and session type is shared by everybody who
writes laps or timing, and only whoever makes one session of two has it alone. Then the writer reads which session it is,
and takes the lock of that session alone. Everything that the locks protect is read after that.

Look for a session to join without a lock, after the upload is committed, and look again with it.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/SessionLock.cs`
- **Not for:** creating a recording, as a new one can't be joined yet, and reading
- **More:** [ADR 0005](decisions/0005-sessions-and-recordings.md)

### One snapshot for an answer of several queries
A repository method that needs several runs them in one `RepeatableRead` transaction without tracking, so that
the parts fit together while a race is being stored.
- **Example:** `src/RaceIntelligence.Persistence.RaceRoom/Repositories/SessionReadRepository.cs`

### A browser may keep what is made of samples
Telemetry is only ever added to, never changed. So as long as a recording, or a lap of it, has the same number of samples,
an answer made of nothing else is the same too. That number, the address and a hash of our own assemblies are its `ETag`,
with `Cache-Control: no-cache`, so the browser asks every time. A time to keep it for would be wrong: samples can still come
after the end of a recording, and a contract changes without a version. The number is read before the samples, never
after, and from the same database server, not from a copy that may be behind.

The last timestamp can't take its place. It is the clock of a gaming PC, which can be put back.
- **Example:** `src/RaceIntelligence.Read.Api/Shared/StoredSamples.cs`
- **Not for:** sessions, laps, timing and names, which change when sessions are joined or a driver gets another name. If a
  migration or a tool ever changes or deletes samples, this has to change with it.
- **Checked by:** `KeptAnswersTests` and `KeptAnswersReadNothingTests`

### It is clear who saves
A telemetry repository does its whole job and commits. A repository in `Identity` only changes the
context, and the endpoint saves once, because one action of an administrator touches several of them.
Don't mix the two in one project.
- **Example:** `src/RaceIntelligence.Identity/Repositories/PersonRepository.cs`

### What belongs together is decided by a function
Whether two recordings are one session is a function without a database. Without enough proof the answer
is no: two sessions can be joined later, but one that was joined by mistake is hard to split.
- **Example:** `src/RaceIntelligence.Core/Sessions/SessionMatcher.cs`
- **Checked by:** `JoinedSessionTests`, which tries every order

### Migrations run outside the service
A container that runs once applies them before the service starts, so the service needs no right to change
tables. Only in development does the service do it itself. How to add one is in
[development.md](development.md#adding-a-database-migration).
- **Checked by:** CI, which makes the schema dumps again and compares

---

## Collector

When a collector records and what it sends is in [collector.md](collector.md). This is about the code.

### One stream of events, given to every observer
The connector turns shared memory into events: session started, sample, standings, lap, session ended. The
collector gives them to every observer, in order. An observer returns at once and does the rest in its own
service, because it runs on the loop that reads the game.
- **Example:** `src/RaceIntelligence.Collector/TelemetryCollectorService.cs`
- **More:** [architecture.md](architecture.md#collector-design)

### A plugin is its registrations
A plugin is one class that adds its options, observer and services. Switched off, it adds nothing. There is
no life cycle to learn beside the host's.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LivePlugin.cs`

### Archive: a limited queue, in order, tried again
Everything to be stored goes into a bounded channel with one reader. When it is full, samples are dropped,
counted and logged. A few places are kept free for sessions and laps. It never waits for room, as that would stop the live view too.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Ingest/Upload/TelemetryUploadService.cs`
- **Not for:** live data, where an old value is worth nothing

### Live: the newest wins
There is one place per kind of message, and a new one replaces one that wasn't sent yet. The collector's
outbox and a viewer's queue in the hub both work this way, so a slow connection gets fewer messages and
never old ones.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LiveOutbox.cs`
- **Not for:** what must all arrive, such as laps. That has a list of its own.

### Try again, and wait longer each time
After a failure the wait doubles up to a limit. It starts over only when a connection has *lasted*, not when
it was opened: a server may accept it and then refuse.
- **Example:** `src/RaceIntelligence.Collector.Plugins.Live/LivePublishService.cs`

### Services stop in reverse order
The service that reads the game is registered last, so it stops first, and the services that send have time
to empty their queues. Never set `ServicesStopConcurrently` in this host.
- **Example:** `src/RaceIntelligence.Collector/CollectorHost.cs`

### The game's memory stays in `Interop`
The structs there have the names and the order of the game's header file, and a block with another
layout is refused. The game's tick counter shows whether it wrote while we copied, and then the copy is thrown away. Outside
`Interop` we use our own types and names.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/Interop/R3ESharedRaw.cs`
- **Checked by:** `R3ESharedRawLayoutTests`, on Windows

### The mapper alone knows about -1
RaceRoom writes -1 for "not available". `R3ETelemetryMapper` turns it into null, or into `Unavailable` for an
enum. The details keep it as RaceRoom sends it. `RecordingMapper` leaves it out when it stores them, because
two who drove together fill in what the other doesn't know.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/R3ETelemetryMapper.cs`

### One small class per question that needs memory
What must be remembered between frames is in a class that answers one question, such as "was this car in the
pit lane". It gets values and gives values, so a list of made-up frames can test it. A question that one frame
answers is a function.
- **Example:** `src/RaceIntelligence.Connectors.RaceRoom/R3EPitLaneTracker.cs`

---

## Live hub

### The connections and the keeper only meet on the bus
The hub has two halves. The connections (`Features`, `Publishers`, `Viewers`) belong to one hub, and there can be several. The
keeper (`Rooms`) knows which sessions there are, and there is one. Messages between them go over `ILiveBus` as bytes, also
in one program. An architecture test checks that neither calls the other.
- **Example:** `src/RaceIntelligence.Web/Shared/Bus/ILiveBus.cs`

### A message may get lost, and the state is sent again
Nothing waits for an answer. What is sent is numbered, and each side says all of what it has again: a hub its collectors every
two seconds, and the keeper everything to a hub that sees a hole. So a new message must be one that can be left out, or be
part of what is sent again. A lap can be missing from the live view when the timing with it is lost just before a collector
leaves. The upload has it.

A hub never refuses a viewer because it doesn't know something itself. The viewer may come from another hub, which heard of
it first. `LiveRoomCopies` asks the keeper, and refuses when the answer to that question doesn't have it either.
- **Example:** `TakeList` in `src/RaceIntelligence.Web/Shared/Rooms/LiveRoomRegistry.cs`
- **Test:** `SeveralHubsTests` loses, repeats and delays messages, replaces the keeper, and compares every page with the keeper

### Another keeper can go on at any time
A hub that is the keeper can stop without a word. So everything that the next one needs is in `ToSaved` and comes back in
`Restore`. What pages can't do without, such as a new room or one that moved, is saved before it is sent. Who is connected is
not saved, because the hubs say that themselves.
- **Example:** `ToSaved` in `src/RaceIntelligence.Web/Shared/Rooms/LiveRoom.cs`
- **Not for:** what the next message brings anyway, such as the timing itself

### The keeper does one thing at a time
Every method of `LiveRoomRegistry` takes its lock, changes a room and sends what has changed before it lets go. So the hubs
hear of the changes in their order. Sending never waits, so no viewer can hold up a collector. A room has no lock and sends
nothing itself.
- **Example:** `src/RaceIntelligence.Web/Shared/Rooms/LiveRoomRegistry.cs`

### Locks are taken in one order
Collectors, keeper, rooms, copies, then viewer. Never take an earlier one while holding a later one.
- **Not for:** a lock that is used in one class and calls nothing else while it is held

### The view of one collector, as a whole
When several collectors see a session, the room takes the standings of one and never mixes fields of two, as
that would be a moment that never was. What only one car knows comes from that car's collector.
- **Example:** `src/RaceIntelligence.Web/Shared/Rooms/LiveRoom.cs`

### Say it once, and again when it changed
A viewer gets the whole state when it joins. After that the state of the session goes out only when
it is different. The list of rooms is repeated, as it also says how long each has been quiet.

### Pass on what you don't need to understand
The hub reads what it needs to place a message. The game's data goes on as the same bytes, so a new channel
changes nothing in the hub.
- **Example:** `src/RaceIntelligence.Web/Features/PublishTelemetry/LiveCarPayload.cs`

### One class per connection
It has the whole conversation from hello to close, with one loop that receives and one that sends, and talks
to `ILiveSocket`, so tests need no network. An ordinary question with one answer is an HTTP endpoint.
- **Example:** `src/RaceIntelligence.Web/Features/WatchSession/ViewerSession.cs`

### Which clock?
What different machines sent is compared by when the hub *received* it, as a gaming PC's clock can be wrong.
Within one session from one collector it is the game's own session time.

---

## Generated code

### Channels are declared once
`channels/raceroom-telemetry.channels` is the only list. A source generator makes the message, the entity, its
mapping, the order for `COPY` and the list for the API, and a script makes the TypeScript. Two lists in a
different order would store one value in the column of another and report success.
- **Example:** `src/RaceIntelligence.RaceRoom.Channels.Generator/Emitters.cs`
- **Checked by:** the generator, `ChannelManifestTests` and CI

### Generated files in git are made again by CI
The schema dumps, `routeTree.gen.ts` and `channels.gen.ts` are committed, so a fresh clone builds at once and a
review shows the change. Never edit them.

### A contract that is written twice is compared
The TypeScript types of the API and the hub are written by hand, and a C# test compares the names of all their fields
with the C# types. `DashboardTypes` reads the TypeScript.
- **Example:** `tests/RaceIntelligence.Web.Tests/Integration/LiveViewContractShapeTests.cs`

---

## Web

### The app describes its game, and shared code asks
Each app has one `SimDefinition` with its charts, channels and calculations. Shared pages get it and never
import from an app. What the list of sessions needs is in `SimBase`, so that it opens without all the charts.
- **Example:** `web/apps/raceroom/app/sim.ts`, and `simBase.ts` beside it
- **Checked by:** ESLint

### The address is the state
Laps, the marked part of the lap and the tab are in the search part of the address, so a link shows the same
thing to somebody else. While something is dragged, a draft is in the component, and the address changes at the
end.
- **Example:** `web/packages/shared/src/compare/comparison.ts`
- **Not for:** the driver followed live, as the next race has others

### Stores outside React, read in slices
Live data and layouts are in plain classes that replace objects and never change them. A component reads one
part with `useSyncExternalStore`, and only those whose part changed are drawn again.
- **Example:** `web/packages/shared/src/live/useLive.ts`

### Data at 60 frames a second goes round React
A chart or number that changes with every frame reads the store and draws itself.
- **Example:** `web/packages/shared/src/race/RecentRows.tsx`
- **More:** [web/README.md](../web/README.md#the-rates)
- **Checked by:** `web/apps/raceroom/app/telemetry/store.test.ts`

### The route loads the page
A file in `app/routes` names the path, checks what is in the address and loads the data. The page is a
component elsewhere. When loading fails, the page says so, with a way back and a way to try again (`PageProblem`).

Each page is a file of its own, which the browser asks for when somebody goes there. The build only does that when
`component` is written out in `app/routes`. What the route itself imports is loaded with the first page, so it is
little. What is not a page, such as the guide beside one, is not loaded with `lazy`: when that file does not come, the
whole screen is gone. It is asked for with `import()`, and the screen says so when it fails (`useGuidePanel.tsx`).
- **Example:** `web/apps/raceroom/app/routes/sessions.$sessionId.tsx`, and `stored/SessionRoute.tsx` in the shared code
- **Checked by:** Look at the sizes that `npm run build` prints. `index` is React, the router and the live connection

### A request has an end
`getJson` gives up when the whole answer is not there after a minute, and the page then offers to try again. It takes the `signal` of whoever asked, so
leaving a page ends what it was loading. What nobody waits for yet has a low `priority`.
- **Example:** `web/packages/shared/src/compare/LapLoader.ts`

### The server says what a page may do
`headers.mjs` lets a page run only the scripts that came with it, and talk only to the hub and the read service. A
script or an address from somewhere else has to be added there, or the browser refuses it. That is only seen on the
built server, because `npm run dev` does not use it.
- **Example:** `web/apps/raceroom/headers.mjs`, and `Portal.cs` for the admin portal
- **Checked by:** `web/apps/raceroom/headers.test.mjs` and `PortalTests.cs`

### A chart is plain data, a draw function and `useCanvas`
A function makes the numbers, another puts them on the canvas, and `useCanvas` takes care of size, sharpness and
colours. It does not draw a chart that is out of sight. The same scale serves drawing and the pointer.
- **Example:** `web/packages/shared/src/compare/drawHistogram.ts`
- **Not for:** few shapes that are pointed at one by one, which are SVG (`CircleOfDoom.tsx`)

### Charts are entries in a list
An entry has a name, a subject, a size, a component and what the guide says. The layout and the guide are made
from the list, so a new chart is a new entry with a page of its own. A chart reads its screen's context.

A chart is only drawn when its data is there. Otherwise its pane says why: from `missing` in the entry, or from
what loads the data (`Without`). What loads data for some charts only does so when one of them is in the tab.

What can be shown and hidden in it is its `parts`, declared once with an id, a name and what each means. The chart,
the list in Edit and the guide all read those. The only prop of a chart is `show`: the ids to draw, in order. The
layout has already put them right, so a chart draws them and does not check. Columns have a class each, because
their number changes.
- **Example:** `web/packages/shared/src/race/charts.tsx`

### The guide is data
A page is an object with sections and terms, and never a component of its own, so that it can be searched and a test
can follow every link. What a chart says about itself is in its entry: `about`, `terms`, `parts` and `needs`. Links
between pages are `GuideLink`, which stays in the panel when the guide is open over a race.
- **Example:** `web/packages/shared/src/guide/pages.tsx`

### Calculations are functions, with the test beside them
Everything that calculates is a function or small class without React.
- **Example:** `web/packages/shared/src/compare/cornerTimes.ts`

### A layout is a tree that is never changed in place
Every change gives a new tree. Only what differs from the ready-made tabs is saved.
- **Example:** `web/packages/shared/src/layout/pane.ts`

### What is saved is read with patience, and what somebody brings is read strictly
A layout in the browser can be from a newer version, so what is unknown in it stays and is not drawn. One that is
imported has somebody who can put it right, so everything unknown is a problem, with its place and what was
perhaps meant.
- **Example:** `readPane` in `web/packages/shared/src/layout/pane.ts`, and
  `web/packages/shared/src/layout/readLayout.ts`

### One look, held by tests
Colours, sizes, weights and spaces have names in `tokens.css`, and stylesheets and canvases use the names. A chart whose text
follows its pane has the class `fits` and says at which width it is full size (`--wide`), so that the names mean the
size that fits.
- **More:** [frontend.md](frontend.md) for how, and [design.md](design.md) for why
- **Checked by:** `web/look.test.ts`, `tokens.test.ts`

---

## Tests

### The real database
Storage and the APIs are tested on a real PostgreSQL in a container. A project starts one and shares it, and
each test uses its own data. Without Docker these tests skip, and on a build server they fail. A rule without a
database is tested as a function.
- **Example:** `tests/RaceIntelligence.Persistence.RaceRoom.Tests/Support/PostgresFixture.cs`
- **More:** [development.md](development.md#tests)

### Names are sentences
A test is named by what must be true, with underscores in C#. The list of tests then reads as a description.
- **Example:** `tests/RaceIntelligence.Web.Tests/Shared/Rooms/LiveRoomRegistryTests.cs`

### Fakes are written by hand
A fake is a small class that keeps what happened in a list. There is no mocking library. Fakes that several
projects need are in a `TestSupport` project, and shared code is tested with a made-up game. When the real class
is cheap, use that.
- **Example:** `tests/RaceIntelligence.Collector.Tests/Support/RecordingObserver.cs`

### Wait for what you expect
A test that waits says which message or state it waits for, with a limit. Not a fixed delay, and not a number of
messages. Waits in our own code use a `FakeTimeProvider` that the test moves. To show that nothing comes, send
something after it that must come.
- **Example:** `tests/RaceIntelligence.Web.Tests/Support/FakeLiveSocket.cs`

### Every field gets a value of its own
In a test that copies or sends an object, every field has a different value, and reflection finds one that was
left out. Two fields that were mixed up only show when their values differ.
- **Example:** `tests/RaceIntelligence.Collector.Plugins.Ingest.Tests/TimingRecorderTests.cs`

### Web tests open the real page
A page test starts the app with its router and answers its requests. Live timing comes from a simulated race that
knows the right answer.
- **Example:** `web/packages/shared/src/race/RaceTracker.test.ts`

### A test must be able to fail
Break the code once and see the test go red before you trust it.

---

## Names and comments

- The namespace is the project's name and then the folders, and the build checks it. No project sets `RootNamespace`.
  Only the extension methods in `ServiceDefaults` are in the framework's namespace, where `Program.cs` finds them.
- A comment gives the reason, or what would go wrong, in short and plain English. It doesn't repeat the code or
  tell its history. When a name already says it, write nothing.
- The style is in `.editorconfig` and Prettier, and isn't discussed in a review. The build checks the rules that all
  code follows, and that a link in a comment (`<see cref="..."/>`) leads somewhere. `dotnet format` fixes most of them.

---

## Not everywhere yet

Where the code doesn't follow this page, and will. Take a line out when it is done.

- The kinds of live messages aren't closed records, and are handled in switch statements.
- The timing of a session is read in two transactions.
- `GapChart`, `Marking` and `TraceRows` draw inside the component.
