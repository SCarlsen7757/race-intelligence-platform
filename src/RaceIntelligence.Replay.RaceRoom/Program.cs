using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Replay.RaceRoom;
using RaceIntelligence.Replay.RaceRoom.Playback;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddProblemAnswers();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var connectionString = builder.Configuration.GetConnectionString("raceintel")
    ?? throw new InvalidOperationException("Connection string 'raceintel' is not configured.");
builder.Services.AddReadOnlyRaceRoomDatabase(connectionString);
builder.Services.AddScoped<ISessionReader, SessionReadRepository>();
builder.Services.AddScoped<IRecordingReader, RecordingReadRepository>();
builder.Services.AddScoped<ITimingReader>(services =>
    new TimingRepository(services.GetRequiredService<RaceRoomDbContext>()));
builder.Services.AddScoped<IPlaybackReader, PlaybackRepository>();

builder.Services.AddOptions<ReplayOptions>()
    .Bind(builder.Configuration.GetSection(ReplayOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Replays>();
builder.Services.AddHostedService(services => services.GetRequiredService<Replays>());

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseProblemAnswers();

app.MapDefaultEndpoints();

// Browsers reach this through the dashboard's own server and never directly, so it needs no allowed origins.
app.MapReplayFeatures();

app.Run();
