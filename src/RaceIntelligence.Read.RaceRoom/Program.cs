using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Read.Api;
using RaceIntelligence.Read.RaceRoom;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Logging, service discovery, resilience, health checks (/health, /alive), and OpenTelemetry.
builder.AddServiceDefaults();

builder.Services.AddProblemAnswers();

// Absent fields are omitted rather than written as null, the same convention the live wire already
// follows (RaceIntelligence.Live.Contracts.View.LiveViewJson) and the one the dashboard's
// hand-mirrored contracts are written against — they type an unreported channel as optional, which
// is only true if it is actually absent.
//
// It is not only tidiness. Most of a telemetry sample is nullable and most laps are untimed, so
// `"lapTimeMs": null` on every row is bytes on the wire for no information, and a client checking
// `!== undefined` reads a present null as a real value. That mismatch is exactly the bug this
// setting removes rather than documents.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

var connectionString = builder.Configuration.GetConnectionString("raceintel")
    ?? throw new InvalidOperationException("Connection string 'raceintel' is not configured.");

builder.Services.AddReadOnlyRaceRoomDatabase(connectionString);
builder.Services.AddScoped<IRecordingReader, RecordingReadRepository>();
builder.Services.AddScoped<ISessionReader, SessionReadRepository>();
builder.Services.AddScoped<ITelemetryReader, TelemetryReadRepository>();
builder.Services.AddScoped<IPlaybackReader, PlaybackRepository>();
builder.Services.AddScoped<ICircuitReader, CircuitRepository>();
builder.Services.AddScoped<IDrivingReader, DrivingRepository>();
builder.Services.AddScoped<ITimingReader, TimingRepository>();

// Laps are megabytes of numbers, often sent over a home connection. HTTPS is safe to compress here:
// no answer holds a secret or repeats what the request said.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseProblemAnswers();

app.UseResponseCompression();

app.MapDefaultEndpoints();

app.MapReadFeatures();
app.MapRaceRoomReadFeatures();

app.Run();

/// <summary>Entry point partial, exposed so Aspire test hosts can reference this assembly's <c>Program</c>.</summary>
public partial class Program;
