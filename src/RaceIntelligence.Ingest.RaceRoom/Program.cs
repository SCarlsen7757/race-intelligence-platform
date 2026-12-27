using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Identity.Client;
using RaceIntelligence.Ingest.Api;
using RaceIntelligence.Ingest.Api.Auth;
using RaceIntelligence.Ingest.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.RaceRoom.Telemetry;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Logging, service discovery, resilience, health checks (/health, /alive), and OpenTelemetry.
builder.AddServiceDefaults();

builder.Services.AddProblemAnswers();

// Deliberately NOT Aspire.Npgsql.* client integration: an ingest API is the only kind of service in
// this platform allowed to hold telemetry-database credentials, and it owns its own plain UseNpgsql
// wiring rather than pulling in Aspire's opinionated health-check/telemetry package for a connection
// it already fully controls.
var connectionString = builder.Configuration.GetConnectionString("raceintel")
    ?? throw new InvalidOperationException("Connection string 'raceintel' is not configured.");

builder.Services.AddIngestApiOptions(builder.Configuration, RaceRoomGame.Identity.Key);

builder.Services.AddDbContext<RaceRoomDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddHealthChecks().AddDbContextCheck<RaceRoomDbContext>();

// NpgsqlDataSource is the bulk telemetry writer's own connection source, kept separate from the
// DbContext because it never touches EF's change tracker (see NpgsqlTelemetryWriter remarks).
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddScoped<ITelemetryWriter<RaceRoomReading>, NpgsqlTelemetryWriter>();

// The identity service knows which driver a collector key belongs to.
builder.Services.AddCollectorKeys(builder.Configuration);

builder.Services.AddIngestRateLimiter();

builder.Services.AddScoped<IRecordingWriter, RecordingWriter>();
builder.Services.AddScoped<ILapWriter, LapWriter>();
builder.Services.AddScoped<ITimingWriter, TimingRepository>();
builder.Services.AddHostedService<MissedJoins>();

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseProblemAnswers();

// Before the endpoints, and exempting everything outside /api/v1 itself — see IngestRateLimiting.
app.UseRateLimiter();
app.UseCollectorKeys();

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

// What the ids of cars and tracks mean. After an update of the list this fills in what was missing.
await using (var scope = app.Services.CreateAsyncScope())
{
    await using var file = app.Environment.ContentRootFileProvider.GetFileInfo("r3e-data.json").CreateReadStream();
    using var list = await JsonDocument.ParseAsync(file);
    var changed = await ContentList.ImportAsync(scope.ServiceProvider.GetRequiredService<RaceRoomDbContext>(), list.RootElement);
    app.Logger.LogInformation("RaceRoom's list of cars and tracks is in the database. {Changed} rows changed.", changed);
}

app.MapIngestFeatures<RaceRoomReading>();

app.Run();

/// <summary>Entry point partial, exposed so <c>Microsoft.AspNetCore.Mvc.Testing</c>/Aspire test hosts can reference this assembly's <c>Program</c>.</summary>
public partial class Program;
