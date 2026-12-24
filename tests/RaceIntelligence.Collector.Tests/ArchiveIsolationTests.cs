using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins.Ingest;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Collector.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Collector.Tests;

public sealed class ArchiveIsolationTests
{
    [Fact]
    public void Shipped_buffer_mode_and_deployment_guide_agree_with_the_plugin_default()
    {
        var config = new ConfigurationBuilder().AddJsonFile("appsettings.json").Build();
        var mode = config.GetValue<BoundedChannelFullMode>("Collector:Ingest:BufferFullMode");
        mode.ShouldBe(BoundedChannelFullMode.DropWrite);
        mode.ShouldBe(new IngestOptions().BufferFullMode);

        var guide = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "deployment.md");
        var bufferRow = File.ReadLines(guide).Single(line => line.StartsWith("| **Buffer full**", StringComparison.Ordinal));
        bufferRow.ShouldContain($"default `{mode}`");
    }

    [Fact]
    public async Task Live_observer_receives_the_next_frame_before_a_slow_lap_post_returns()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Collector:Ingest:ApiKey"] = "test-key",
            ["Collector:Ingest:BaseUrl"] = "http://localhost/",
        });
        builder.Services.AddSingleton(TimeProvider.System);
        new IngestPlugin<FakeSample>().Register(builder);
        using var handler = new SlowLapHandler();
        builder.Services.AddHttpClient(nameof(IIngestClient)).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var host = builder.Build();
        var archive = host.Services.GetRequiredService<IngestObserver<FakeSample>>();
        var live = new RecordingObserver("live");
        var session = SessionInfoFactory.Create();
        var now = DateTimeOffset.UtcNow;
        await using var source = new ScriptedTelemetrySource(
        [
            new SessionStarted { Session = session, OccurredAtUtc = now },
            new LapCompleted
            {
                Lap = new LapInfo { RecordingId = session.RecordingId, LapNumber = 1 },
                OccurredAtUtc = now,
            },
            new TelemetrySampleReceived<FakeSample>
            {
                Sample = FakeSample.Create(session.RecordingId, 42),
                OccurredAtUtc = now,
            },
        ]);
        using var collector = new TelemetryCollectorService<FakeSample>(source, [archive], [archive, live], [],
            NullLogger<TelemetryCollectorService<FakeSample>>.Instance);
        await host.StartAsync(ct);
        await collector.StartAsync(ct);
        try
        {
            await handler.Entered.Task.WaitAsync(ct);
            while (source.YieldedEventCount < 3)
            {
                await Task.Delay(10, ct);
            }

            live.Calls.ShouldContain("sample:42");
            handler.Release.Task.IsCompleted.ShouldBeFalse();
        }
        finally
        {
            handler.Release.TrySetResult();
            await collector.StopAsync(ct);
            await host.StopAsync(ct);
        }
    }

    private sealed class SlowLapHandler : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/laps", StringComparison.Ordinal))
            {
                Entered.SetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"accepted":1,"duplicates":0,"serverReceivedAtUnixMs":0}"""),
            };
        }
    }
}
