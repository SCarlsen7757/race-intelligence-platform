// Local development inner loop only.
//
// This starts PostgreSQL, the backend services, the web apps and the collector on one machine, so
// everything can be run and debugged with one command. It is NOT the production topology: there the
// collector runs on the gaming PC, which has the simulator's shared memory, and everything else
// runs on the home server. Aspire launches neither.
//
// There is no lock-in. ServiceDefaults is a thin wrapper over standard Microsoft.Extensions and
// OpenTelemetry APIs, so the services behave the same in a container or via plain `dotnet run`.

using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// AspireAppFixture boots this same AppHost graph for integration tests, and sets this so its
// Postgres resource never shares a port or data volume with a real dev run.
bool isIntegrationTest = builder.Configuration.GetValue<bool>("RaceIntelligence:IsIntegrationTest");

// All generated on the first run and kept by Aspire outside the repository, so a fresh clone needs no
// setup. docs/development.md shows where they are.
//
// The key of the collector started below. The identity service creates its driver.
var collectorKey = AddSecret("collector-key");

// What the ingest API and the hub look up collector keys with. It opens nothing else: people use
// the identity service through the admin portal, with a login of their own.
var identityServiceKey = AddSecret("identity-service-key");

// Kept, because a database volume only opens with the password it was created with.
var postgresPassword = AddSecret("postgres-password");

// The major version the compose files and the tests use, rather than Aspire's default.
const string postgresVersion = "19";

var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: isIntegrationTest ? null : 55432)
    .WithImageTag(postgresVersion);

// Keeps telemetry across AppHost restarts. Skipped for integration tests, which must get a
// throwaway container instead of the real dev database's volume.
//
// The version is in the volume's name because PostgreSQL refuses to start on a volume that holds
// another major version's data. A new version starts with an empty database, and the old one is kept.
if (!isIntegrationTest)
{
    postgres.WithDataVolume(VolumeNameGenerator.Generate(postgres, $"data-{postgresVersion}"));
}

var database = postgres.AddDatabase("raceintel");

// The identity registry, in a database of its own.
//
// One PostgreSQL server here because this is a single-machine inner loop, but a separate database
// on it — and that separation is the design rather than a convenience. Storage is one database per
// simulator, and the registry is the one thing that cannot be: it has to outlive any of them, so
// restoring RaceRoom's database must not take another simulator's mapping with it. See ADR 0002.
var identityDatabase = postgres.AddDatabase("identity");

// The drivers and their collector keys. The only other service with database credentials, and only
// for its own database.
var identityApi = builder.AddDotnetProject("identity-api", "../RaceIntelligence.Identity.Api/RaceIntelligence.Identity.Api.csproj")
    .WithReference(identityDatabase)
    .WaitFor(identityDatabase)
    .WithEnvironment("Identity__ServiceKey", identityServiceKey)
    // The simulators the admin portal offers to choose from.
    .WithEnvironment("Identity__Sims__raceroom", "RaceRoom")
    .WithEnvironment("Identity__KnownKey", collectorKey)
    // Over http, because https only answers where the .NET development certificate is trusted.
    .WithHttpHealthCheck("/health", endpointName: "http");

var ingestApi = builder.AddDotnetProject("ingest-api", "../RaceIntelligence.Ingest.RaceRoom/RaceIntelligence.Ingest.RaceRoom.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithEnvironment("Identity__BaseUrl", identityApi.GetEndpoint("http"))
    .WithEnvironment("Identity__ServiceKey", identityServiceKey)
    .WaitFor(identityApi)
    // Which simulator this database holds. One per simulator now (ADR 0001), so the ingest API
    // refuses a session claiming any other — and refuses to start at all without this, because an
    // ingest API that accepts anything is the silent mixing the split exists to prevent.
    .WithEnvironment("Ingest__GameKey", "raceroom")
    // Its database is for development, so it may hold races that nobody has driven.
    .WithEnvironment("Ingest__AllowSimulated", "true")
    // It answers when it has made the tables, which the services that wait for it need.
    .WithHttpHealthCheck("/health", endpointName: "http");

// RaceRoom's read API: the same database as the ingest API above, reached read-only.
//
// A separate service rather than more endpoints on the ingest host, because the two have opposite
// exposure. The ingest host holds keys and is written to be presented one; this one holds no key at
// all and is the half a browser is meant to reach. Merging them would mean picking one posture for
// both, and the safe pick would put a key in the dashboard's bundle where it is not a secret.
//
// It gets no API key parameter for that reason — it has nothing to authenticate. What limits it is
// the origin allowlist wired below, and that it cannot write.
var readApi = builder.AddDotnetProject("read-api", "../RaceIntelligence.Read.RaceRoom/RaceIntelligence.Read.RaceRoom.csproj")
    .WithReference(database)
    .WaitFor(database)
    // After the ingest API, which owns the schema and applies the migrations in development. This
    // host deliberately does not migrate, so starting it against an unprepared database would fail
    // on the first query instead of quietly creating tables it does not own.
    .WaitFor(ingestApi)
    .WithHttpHealthCheck("/health", endpointName: "http");

// The live dashboard hub. It holds no database credentials either — everything it serves is in
// memory and arrives over the publishing socket — so unlike the ingest API it gets no reference to
// the database.
//
// Declared before the collector because the collector references it. Aspire resolves references
// against resources already added to the builder, so the reverse order would not compile away
// cleanly — it would simply fail to wire the collector to a hub it could not yet name.
var web = builder.AddDotnetProject("web", "../RaceIntelligence.Web/RaceIntelligence.Web.csproj")
    .WithEnvironment("Identity__BaseUrl", identityApi.GetEndpoint("http"))
    .WithEnvironment("Identity__ServiceKey", identityServiceKey)
    .WaitFor(identityApi);

// The RaceRoom dashboard, as its own Node process on its own origin. The browser opens its
// WebSocket straight at the hub: proxying through Node would add a connection and force that event
// loop to re-emit every focus frame sixty times a second.
//
// Two origins means two things have to agree, and both are wired here rather than written down in
// a README that drifts: the dashboard is told where the hub is, and the hub is told which origin to
// accept. Aspire allocates the ports, so neither side has one hard-coded.
//
// HUB_URL is read by Vite at config time here, so it must be set before the process starts — which
// it is, as an environment variable, exactly like the collector's BaseUrl. A deployed dashboard
// gets this at run time instead, injected into the document by server.mjs; the dev server has no
// server.mjs in front of it, so the config-time value is what a `npm run dev` session uses.
// The http endpoint rather than https for the same reason as the collector below: it is the one
// that exists under either launch profile.
var dashboard = builder.AddViteApp("dashboard", "../../web/apps/raceroom")
    .WithEnvironment("HUB_URL", web.GetEndpoint("http"))
    // READ_URL is the second origin, and it arrives the same way HUB_URL does. Two URLs because
    // history and live genuinely come from two services — the hub holds no database and the read
    // API holds no live state.
    .WithEnvironment("READ_URL", readApi.GetEndpoint("http"))
    .WaitFor(web)
    .WaitFor(readApi);

// The integration tests have no use for these two.
if (!isIntegrationTest)
{
    // Plays stored sessions again through the hub, which lets it in with this key. The dashboard passes
    // requests on to it, so browsers never need its address.
    var replayKey = AddSecret("replay-key");
    web.WithEnvironment("Live__ReplayKeys__raceroom", replayKey);
    var replay = builder.AddDotnetProject("replay", "../RaceIntelligence.Replay.RaceRoom/RaceIntelligence.Replay.RaceRoom.csproj")
        .WithReference(database)
        .WaitFor(ingestApi)
        .WaitFor(web)
        .WithEnvironment("Replay__Key", replayKey)
        .WithEnvironment("Replay__HubUrl", ReferenceExpression.Create($"{web.GetEndpoint("http")}/"));
    dashboard.WithEnvironment("REPLAY_URL", replay.GetEndpoint("http"));

    // The admin portal's dev server. Deployed, its files are part of the identity service's own image.
    builder.AddViteApp("admin", "../../web/apps/admin")
        // The dashboard already installs the packages of the workspace they share, and two installs
        // in one folder at the same time break each other.
        .WithNpm(install: false)
        .WithEnvironment("IDENTITY_URL", identityApi.GetEndpoint("http"))
        .WaitFor(dashboard)
        .WaitFor(identityApi);
}

// Stated after the dashboard exists, because it names the dashboard's endpoint. There is no cycle:
// Aspire allocates every endpoint before it resolves any environment variable, so the two
// references below resolve against addresses that are already decided.
//
// __0 is the configuration binder's array syntax — Live:AllowedOrigins is a list, and this is its
// first entry. Without it the hub refuses to boot rather than accepting every origin, which is the
// whole point of the setting.
web.WithEnvironment("Live__AllowedOrigins__0", dashboard.GetEndpoint("http"));

// The same handshake for the read API, and the same reason it cannot be defaulted: an empty
// Read:AllowedOrigins would mean "accept every origin", so the read host refuses to start without
// this rather than starting permissively.
readApi.WithEnvironment("Read__AllowedOrigins__0", dashboard.GetEndpoint("http"));

// The collector holds no database credentials by design — it reaches the database only through
// the ingest API.
//
// The two hops are wired differently, and the difference is not cosmetic.
//
// Ingest goes over HttpClient, so it gets the logical name: WithReference publishes the API's
// endpoints as services__ingest-api__<scheme>__<index>, and ServiceDefaults' service-discovery
// handler resolves them. "https+http" means prefer https and fall back to http, so neither a port
// number nor a launch-profile choice is baked in anywhere.
//
// Live publishing goes over a raw ClientWebSocket, which never passes through an HttpClient and so
// is never seen by the service-discovery handler. A logical name there would reach the collector
// unresolved and fail DNS. The hub's endpoint is therefore injected already resolved — Aspire
// substitutes the real address at launch, which keeps the port out of source control just the same.
//
// The http endpoint rather than https, because it is the one that exists under either launch
// profile: the "https" profile binds both, the "http" profile binds only http. Everything here is
// loopback on one machine, so there is nothing on the wire to protect; the hop that crosses a
// network in production is the tunnel, which terminates its own TLS.
//
// Live publishing is switched on here, unlike the shipped default: the whole point of running the
// AppHost graph is to exercise the full pipeline, and a collector that archived but never published
// would leave the dashboard permanently empty in the one environment built to demonstrate it.
//
// The trailing slash on the endpoint is not decoration. An endpoint reference resolves to a bare
// origin with no trailing slash, and the collector combines this base with a relative publish path
// via Uri(Uri, string) — which replaces the last segment of a base that does not end in one. The
// same rule is what [ServiceUrl] enforces, so without the slash the collector refuses to start.
builder.AddDotnetProject("collector", "../RaceIntelligence.Collector.RaceRoom/RaceIntelligence.Collector.RaceRoom.csproj")
    .WithReference(ingestApi)
    .WaitFor(ingestApi)
    .WaitFor(web)
    .WithEnvironment("Collector__Ingest__ApiKey", collectorKey)
    .WithEnvironment("Collector__Ingest__BaseUrl", "https+http://ingest-api/")
    .WithEnvironment("Collector__Live__Enabled", "true")
    .WithEnvironment("Collector__Live__ApiKey", collectorKey)
    .WithEnvironment(
        "Collector__Live__BaseUrl",
        ReferenceExpression.Create($"{web.GetEndpoint("http")}/"));

builder.Build().Run();

IResourceBuilder<ParameterResource> AddSecret(string name) =>
    builder.AddParameter(name, new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
