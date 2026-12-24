using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using RaceIntelligence.Collector.Plugins.Ingest.Buffering;
using RaceIntelligence.Collector.Plugins.Ingest.Tests.Support;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Upload;

public sealed class TimingUploadTests
{
    private readonly SessionInfo _session = SessionInfoFactory.Create();
    private readonly List<string> _log = [];

    private SessionStandings Standings(double seconds, params string[] names) => new()
    {
        SessionId = _session.SessionId,
        CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(seconds),
        SimulationTime = seconds,
        Drivers = [.. names.Select((name, slot) => new DriverStanding { DisplayName = name, SlotId = slot })],
    };

    private async Task RunAsync(
        RecordingIngestClient client, Func<IngestObserver<FakeSample>, CancellationToken, Task> drive)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        var clock = new FakeTimeProvider();
        await using var buffer = new ChannelTelemetryBuffer<FakeSample>(
            1_000, BoundedChannelFullMode.DropWrite, NullLogger<ChannelTelemetryBuffer<FakeSample>>.Instance);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        using var service = new TelemetryUploadService<FakeSample>(buffer, client, Options.Create(new IngestOptions()),
            clock, NullLogger<TelemetryUploadService<FakeSample>>.Instance);
        await observer.OnSessionStartedAsync(_session, ct);
        await drive(observer, ct);
        observer.OnSampleStreamCompleted();
        await service.StartAsync(ct);
        while (!service.ExecuteTask!.IsCompleted)
        {
            ct.ThrowIfCancellationRequested();
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5, ct);
        }

        await service.StopAsync(ct);
    }

    [Fact]
    public async Task Timing_is_sent_after_the_samples_with_everyone_in_it_once_and_the_end_is_not_lost()
    {
        var client = new RecordingIngestClient(_log);

        await RunAsync(client, async (observer, ct) =>
        {
            observer.OnStandings(Standings(1, "Anna", "Bo"), ct);
            observer.OnSample(FakeSample.Create(_session.SessionId, 1), ct);
            observer.OnStandings(Standings(2, "Anna", "Carl"), ct);
            observer.OnStandings(Standings(2.1, "Anna"), ct);
            await observer.OnSessionEndedAsync(_session.SessionId, DateTimeOffset.UtcNow, ct);
            observer.OnStandings(Standings(3, "Anna"), ct);
        });

        var id = _session.SessionId;
        _log.ShouldBe([$"CreateSession:{id}", $"UploadBatch:{id}:1", $"UploadTiming:{id}:3", $"UpdateSession:{id}"]);
        var batch = client.UploadedTiming.ShouldHaveSingleItem();
        batch.Entries.Select(entry => entry.DisplayName).ShouldBe(["Anna", "Bo", "Carl"]);
        batch.Snapshots.Select(snapshot => snapshot.Cars.Count).ShouldBe([2, 2, 1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Timing_that_the_server_refuses_is_given_up_and_the_samples_go_on(HttpStatusCode status)
    {
        var client = new RecordingIngestClient(_log)
        {
            FailTimingWith = new HttpRequestException("Refused", null, status),
        };

        await RunAsync(client, async (observer, ct) =>
        {
            for (var lap = 1; lap <= 3; lap++)
            {
                observer.OnSample(FakeSample.Create(_session.SessionId, lap), ct);
                observer.OnStandings(Standings(lap, "Anna"), ct);
                await observer.OnLapCompletedAsync(new LapInfo { SessionId = _session.SessionId, LapNumber = lap }, ct);
            }
        });

        client.UploadedBatches.Count.ShouldBe(3);
        client.RecordedLaps.Count.ShouldBe(3);
        client.UploadedTiming.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_long_backlog_of_timing_alone_is_split()
    {
        var client = new RecordingIngestClient(_log);

        await RunAsync(client, (observer, ct) =>
        {
            for (var i = 0; i < 130; i++)
            {
                observer.OnStandings(Standings(i, "Anna"), ct);
            }

            return Task.CompletedTask;
        });

        client.UploadedTiming.Select(batch => batch.Snapshots.Count).ShouldAllBe(count => count <= 60);
        client.UploadedTiming.SelectMany(batch => batch.Snapshots).Select(snapshot => snapshot.SnapshotNumber)
            .ShouldBe(Enumerable.Range(0, 130));
    }
}
