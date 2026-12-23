using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api;
using RaceIntelligence.Ingest.Api.Auth;
using Shouldly;

namespace RaceIntelligence.Collector.Tests;

/// <summary>
/// Sends a simulator with no speed, engine speed or tyres through the shared collector and the
/// shared ingest API. What it reports arrives unchanged, and nothing is made up for what it lacks.
/// </summary>
public sealed class OtherSimulatorTests
{
    [Fact]
    public async Task A_simulator_without_speed_or_tyres_is_archived_as_it_reported()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var store = new MemoryStore();
        await using var api = await StartIngestAsync(store, ct);

        var now = DateTimeOffset.UtcNow;
        var session = SessionInfoFactory.Create() with { Details = JsonElement.Parse("""{"wind":"north"}""") };
        var lap = new LapInfo
        {
            SessionId = session.SessionId,
            LapNumber = 1,
            LapTime = TimeSpan.FromSeconds(80),
            IsValid = true,
            Details = JsonElement.Parse("""{"tacks":4}"""),
        };
        FakeSample[] samples = [FakeSample.Create(session.SessionId, 0), FakeSample.Create(session.SessionId, 1)];
        await using var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = now },
            .. samples.Select(sample => (TelemetryEvent<FakeSample>)new TelemetrySampleReceived<FakeSample> { Sample = sample, OccurredAtUtc = now }),
            new LapCompleted { Lap = lap, OccurredAtUtc = now },
            new SessionEnded { SessionId = session.SessionId, OccurredAtUtc = now },
        ]);

        using var host = CreateCollector(api.Urls.Single() + "/");
        var archive = host.Services.GetRequiredService<IngestObserver<FakeSample>>();
        using var collector = new TelemetryCollectorService<FakeSample>(
            source, [archive], [archive], [], NullLogger<TelemetryCollectorService<FakeSample>>.Instance);
        await host.StartAsync(ct);
        await collector.StartAsync(ct);
        await store.Ended.Task.WaitAsync(ct);
        await collector.StopAsync(ct);
        await host.StopAsync(ct);

        store.Samples.ShouldBe(samples);
        var storedSession = store.Sessions.ShouldHaveSingleItem();
        storedSession.GameVersion.Game.Key.ShouldBe(session.GameVersion.Game.Key);
        storedSession.Details.ShouldNotBeNull().GetRawText().ShouldBe("""{"wind":"north"}""");
        var storedLap = store.Laps.ShouldHaveSingleItem();
        storedLap.LapTime.ShouldBe(lap.LapTime);
        storedLap.Details.ShouldNotBeNull().GetRawText().ShouldBe("""{"tacks":4}""");
    }

    private static async Task<WebApplication> StartIngestAsync(MemoryStore store, CancellationToken ct)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["Ingest:GameKey"] = SessionInfoFactory.Create().GameVersion.Game.Key;
        builder.Services.Configure<IngestAuthOptions>(options => options.ApiKeys["test"] = "test-key");
        builder.Services.AddSingleton<CollectorKeyGate>();
        builder.Services.AddSingleton<ISessionWriter>(store);
        builder.Services.AddSingleton<ISessionReader>(store);
        builder.Services.AddSingleton<ILapWriter>(store);
        builder.Services.AddSingleton<ITelemetryWriter<FakeSample>>(store);
        var app = builder.Build();
        app.MapIngestFeatures<FakeSample>();
        await app.StartAsync(ct);
        return app;
    }

    private static IHost CreateCollector(string ingestUrl)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Collector:Ingest:ApiKey"] = "test-key",
            ["Collector:Ingest:BaseUrl"] = ingestUrl,
        });
        builder.Services.AddSingleton(TimeProvider.System);
        new IngestPlugin<FakeSample>().Register(builder);
        return builder.Build();
    }

    private sealed class MemoryStore : ISessionWriter, ISessionReader, ILapWriter, ITelemetryWriter<FakeSample>
    {
        public ConcurrentQueue<SessionInfo> Sessions { get; } = [];
        public ConcurrentQueue<LapInfo> Laps { get; } = [];
        public ConcurrentQueue<FakeSample> Samples { get; } = [];
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<CreateSessionResult> CreateAsync(SessionInfo session, int schemaVersion, CancellationToken ct)
        {
            Sessions.Enqueue(session);
            return Task.FromResult<CreateSessionResult>(new SessionCreated());
        }

        public Task<bool> UpdateAsync(Guid sessionId, SessionUpdate update, CancellationToken ct)
        {
            Ended.TrySetResult();
            return Task.FromResult(true);
        }

        public Task<RecordLapResult> UpsertAsync(LapInfo lap, CancellationToken ct)
        {
            Laps.Enqueue(lap);
            return Task.FromResult<RecordLapResult>(new LapRecorded());
        }

        public Task<TelemetryWriteResult> WriteAsync(Guid sessionId, IReadOnlyList<FakeSample> samples, CancellationToken ct)
        {
            foreach (var sample in samples)
            {
                Samples.Enqueue(sample);
            }

            return Task.FromResult(new TelemetryWriteResult(samples.Count, 0));
        }

        public Task<bool> ExistsAsync(Guid id, CancellationToken ct) => Task.FromResult(Sessions.Any(s => s.SessionId == id));

        public Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, CancellationToken ct) => throw new NotSupportedException();

        public Task<StoredSession?> FindAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid sessionId, CancellationToken ct) => throw new NotSupportedException();
    }
}
