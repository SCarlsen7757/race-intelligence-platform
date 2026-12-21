using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaceIntelligence.Ingest.Api;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Persistence.Core;
using RaceIntelligence.Persistence.Core.Bulk;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .WriteTo.Console());

// Service discovery, resilience, health checks (/health, /alive), and OpenTelemetry.
builder.AddServiceDefaults();

// RFC 7807 ProblemDetails for unhandled errors and the framework's own 4xx responses.
builder.Services.AddProblemDetails();

// Deliberately NOT Aspire.Npgsql.* client integration: an ingest API is the only kind of service in
// this platform allowed to hold telemetry-database credentials, and it owns its own plain UseNpgsql
// wiring rather than pulling in Aspire's opinionated health-check/telemetry package for a connection
// it already fully controls.
var connectionString = builder.Configuration.GetConnectionString("raceintel")
    ?? throw new InvalidOperationException("Connection string 'raceintel' is not configured.");

// Which simulator this database holds. One per simulator (ADR 0001), so this is not optional and
// there is no sensible default: an ingest API with no simulator configured cannot tell a post it
// should store from one it should refuse, and "accept anything" is precisely the silent mixing the
// split was made to prevent.
//
// This host is RaceRoom's, so the value is effectively fixed — but it stays configuration rather
// than a constant, because the check belongs to the shared endpoint and every host answers it the
// same way.
_ = builder.Configuration["Ingest:GameKey"]
    ?? throw new InvalidOperationException(
        "'Ingest:GameKey' is not configured. Each ingest API serves exactly one simulator; set it to that simulator's game key (e.g. 'raceroom').");

// The concrete store, registered as the shape the endpoints know. This is the whole of what makes
// this host RaceRoom's rather than any other simulator's: the endpoints below are the same code
// either way, and only these two lines name a schema.
builder.Services.AddDbContext<RaceRoomDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<TelemetryDbContext>(sp => sp.GetRequiredService<RaceRoomDbContext>());

// NpgsqlDataSource is the bulk telemetry writer's own connection source, kept separate from the
// DbContext because it never touches EF's change tracker (see NpgsqlTelemetryWriter remarks).
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddScoped<ITelemetryWriter, NpgsqlTelemetryWriter>();

// Per-collector keys, validated at startup. There is more than one collector now — one beside the
// server, one on another driver's network — so a single shared secret would mean revoking either
// revokes both. An ingest API with no keys configured refuses to boot rather than 401-ing every
// request, which would look like a client bug rather than the server misconfiguration it is.
builder.Services.AddOptions<IngestAuthOptions>()
    .Bind(builder.Configuration.GetSection(IngestAuthOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<CollectorKeyGate>();

builder.Services.AddIngestRateLimiter();

builder.Services.AddScoped<GameVersionRepository>();
builder.Services.AddScoped<TrackRepository>();
builder.Services.AddScoped<CarRepository>();
builder.Services.AddScoped<DriverRepository>();
builder.Services.AddScoped<ILapWriter, LapWriter>();

var app = builder.Build();

app.UseSerilogRequestLogging();

// Before the endpoints, and exempting everything outside /api/v1 itself — see IngestRateLimiting.
app.UseRateLimiter();

app.MapDefaultEndpoints();

// Aspire's inner loop expects a fresh dev database to already be up to date; production
// deployments apply migrations out-of-band (a deliberate, explicit step) rather than at process
// startup. The migrations are RaceRoom's own — see RaceIntelligence.Persistence.RaceRoom.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<RaceRoomDbContext>();
    await db.Database.MigrateAsync();
}

app.MapIngestFeatures();

app.Run();

/// <summary>Entry point partial, exposed so <c>Microsoft.AspNetCore.Mvc.Testing</c>/Aspire test hosts can reference this assembly's <c>Program</c>.</summary>
public partial class Program;
