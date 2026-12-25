using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins.Ingest.Buffering;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Buffering;

public class ChannelTelemetryBufferTests
{
    private static ChannelTelemetryBuffer<FakeSample> CreateBuffer(int capacity) =>
        new(capacity, NullLogger<ChannelTelemetryBuffer<FakeSample>>.Instance);

    [Fact]
    public async Task TryWrite_then_TryRead_round_trips_the_same_sample()
    {
        await using var buffer = CreateBuffer(capacity: 10);
        var sample = FakeSample.Create(Guid.NewGuid(), sequenceNumber: 42);

        bool written = buffer.TryWrite(sample);
        bool read = buffer.TryRead(out var readBack);

        written.ShouldBeTrue();
        read.ShouldBeTrue();
        readBack.Value.ShouldBeSameAs(sample);
    }

    [Fact]
    public async Task Metrics_track_writes_reads_and_current_depth_accurately()
    {
        await using var buffer = CreateBuffer(capacity: 10);
        var recordingId = Guid.NewGuid();

        buffer.TryWrite(FakeSample.Create(recordingId, 0));
        buffer.TryWrite(FakeSample.Create(recordingId, 1));
        buffer.TryWrite(FakeSample.Create(recordingId, 2));
        buffer.TryRead(out _);

        var metrics = buffer.Metrics;
        metrics.TotalWritten.ShouldBe(3);
        metrics.TotalRead.ShouldBe(1);
        metrics.TotalDropped.ShouldBe(0);
        metrics.CurrentDepth.ShouldBe(2);
    }

    [Fact]
    public async Task The_result_of_a_session_still_gets_in_when_the_queue_is_full()
    {
        await using var buffer = CreateBuffer(capacity: 1);
        var timing = new SessionTiming(
            Guid.NewGuid(), [], new TimingSnapshot { SnapshotNumber = 0, CapturedAtUtc = DateTimeOffset.UnixEpoch, Cars = [] }, [], []);
        buffer.TryWrite(timing).ShouldBeTrue();

        buffer.TryWrite(timing).ShouldBeFalse();
        buffer.TryWrite(timing with { IsLast = true }).ShouldBeTrue();
    }

    [Fact]
    public async Task Samples_are_dropped_and_counted_once_capacity_is_reached()
    {
        await using var buffer = CreateBuffer(capacity: 2);
        var recordingId = Guid.NewGuid();

        bool first = buffer.TryWrite(FakeSample.Create(recordingId, 0));
        bool second = buffer.TryWrite(FakeSample.Create(recordingId, 1));
        bool third = buffer.TryWrite(FakeSample.Create(recordingId, 2));

        first.ShouldBeTrue();
        second.ShouldBeTrue();
        third.ShouldBeFalse();

        var metrics = buffer.Metrics;
        metrics.TotalWritten.ShouldBe(2);
        metrics.TotalDropped.ShouldBe(1);
        metrics.CurrentDepth.ShouldBe(2);
    }

    [Fact]
    public async Task A_full_queue_reserves_space_for_the_next_session()
    {
        await using var buffer = CreateBuffer(capacity: 1);
        var id = Guid.NewGuid();
        buffer.TryWrite(FakeSample.Create(id, 1)).ShouldBeTrue();
        buffer.TryWrite(FakeSample.Create(id, 2)).ShouldBeFalse();
        var session = SessionInfoFactory.Create();
        buffer.TryWrite(session).ShouldBeTrue();
        buffer.TryRead(out _).ShouldBeTrue();
        buffer.TryRead(out var next).ShouldBeTrue();
        next.Value.ShouldBeSameAs(session);
        buffer.Metrics.TotalDropped.ShouldBe(1);
    }

    [Fact]
    public async Task A_pending_registration_warns_once_and_still_precedes_samples_after_recovery()
    {
        var logger = new CapturingLogger<ChannelTelemetryBuffer<FakeSample>>();
        await using var buffer = new ChannelTelemetryBuffer<FakeSample>(1, logger);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var previous = Guid.NewGuid();
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }).ShouldBeTrue();
        }

        var start = SessionInfoFactory.Create();
        observer.OnSessionStarted(start);
        for (int i = 0; i < 600; i++)
        {
            observer.OnSample(FakeSample.Create(start.RecordingId, i));
        }

        logger.Entries.Count.ShouldBe(1);
        logger.Entries[0].Message.ShouldContain(start.RecordingId.ToString());
        buffer.Metrics.TotalDropped.ShouldBe(601);
        while (buffer.TryRead(out _)) { }
        var next = FakeSample.Create(start.RecordingId, 600);
        observer.OnSample(next);
        buffer.TryRead(out var registration).ShouldBeTrue();
        registration.Value.ShouldBeSameAs(start);
        buffer.TryRead(out var sample).ShouldBeTrue();
        sample.Value.ShouldBeSameAs(next);
    }

    [Fact]
    public async Task Ending_a_session_while_registration_is_blocked_prevents_late_registration()
    {
        var logger = new CapturingLogger<IngestObserver<FakeSample>>();
        var queueLog = new CapturingLogger<ChannelTelemetryBuffer<FakeSample>>();
        await using var buffer = new ChannelTelemetryBuffer<FakeSample>(1, queueLog);
        var observer = new IngestObserver<FakeSample>(buffer, logger);
        var previous = Guid.NewGuid();
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }).ShouldBeTrue();
        }

        var session = SessionInfoFactory.Create();
        observer.OnSessionStarted(session);
        observer.OnLapCompleted(new LapInfo { RecordingId = session.RecordingId, LapNumber = 3 });
        observer.OnSessionEnded(session.RecordingId, DateTimeOffset.UtcNow);
        logger.Entries.ShouldContain(e => e.Message.Contains("Dropped lap 3"));
        logger.Entries.ShouldContain(e => e.Message.Contains("ended before"));
        queueLog.Entries.ShouldHaveSingleItem().Message.ShouldContain(session.RecordingId.ToString());

        while (buffer.TryRead(out _)) { }
        var late = FakeSample.Create(session.RecordingId);
        observer.OnSample(late);
        buffer.Metrics.CurrentDepth.ShouldBe(0);
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }).ShouldBeTrue();
        }

        var next = SessionInfoFactory.Create();
        observer.OnSessionStarted(next);
        observer.OnSample(FakeSample.Create(next.RecordingId));
        queueLog.Entries.Count.ShouldBe(2);
        queueLog.Entries[1].Message.ShouldContain(next.RecordingId.ToString());
        while (buffer.TryRead(out _)) { }
        observer.OnSample(FakeSample.Create(next.RecordingId, 1));
        buffer.TryRead(out var registration).ShouldBeTrue();
        registration.Value.ShouldBeSameAs(next);
    }

    /// <summary>The collector may be stopping, with a server that is away. Without its end a recording stays open for good.</summary>
    [Fact]
    public async Task There_is_room_for_the_end_of_a_session_when_samples_fill_the_queue()
    {
        await using var buffer = CreateBuffer(capacity: 2);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var session = SessionInfoFactory.Create();

        observer.OnSessionStarted(session);
        observer.OnSample(FakeSample.Create(session.RecordingId, 0));
        observer.OnSample(FakeSample.Create(session.RecordingId, 1));
        observer.OnSessionEnded(session.RecordingId, DateTimeOffset.UtcNow);

        ReadAll(buffer).Select(item => item.Value?.GetType())
            .ShouldBe([typeof(SessionInfo), typeof(FakeSample), typeof(FakeSample), typeof(SessionEnded)]);
    }

    [Fact]
    public async Task The_end_of_a_session_and_its_result_get_in_when_laps_have_taken_every_place()
    {
        await using var buffer = CreateBuffer(capacity: 1);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var session = SessionInfoFactory.Create();
        observer.OnSessionStarted(session);
        var standings = new SessionStandings
        {
            RecordingId = session.RecordingId,
            CapturedAtUtc = DateTimeOffset.UnixEpoch,
            Drivers = [new DriverStanding { DisplayName = "Anna", SimDriverId = "1" }],
        };
        observer.OnStandings(standings);
        // Too soon after the first to be sent, so it is kept for the end.
        observer.OnStandings(standings with { CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMilliseconds(100) });
        for (int lap = 1; lap <= 100; lap++)
        {
            observer.OnLapCompleted(new LapInfo { RecordingId = session.RecordingId, LapNumber = lap });
        }

        observer.OnSessionEnded(session.RecordingId, DateTimeOffset.UtcNow);

        var queued = ReadAll(buffer);
        queued.Count(item => item is LapInfo).ShouldBe(63);
        queued[^2].Value.ShouldBeOfType<SessionTiming>().IsLast.ShouldBeTrue();
        queued[^1].Value.ShouldBeOfType<SessionEnded>();
    }

    [Fact]
    public async Task A_queue_that_was_full_of_laps_takes_samples_again_afterwards()
    {
        await using var buffer = CreateBuffer(capacity: 1);
        var id = Guid.NewGuid();
        for (int round = 0; round < 3; round++)
        {
            for (int lap = 0; lap < 100; lap++)
            {
                buffer.TryWrite(new LapInfo { RecordingId = id, LapNumber = lap });
            }

            buffer.TryWrite(FakeSample.Create(id, round)).ShouldBeTrue();
            ReadAll(buffer).Count.ShouldBe(65);
        }
    }

    private static List<ArchiveItem<FakeSample>> ReadAll(ChannelTelemetryBuffer<FakeSample> buffer)
    {
        var items = new List<ArchiveItem<FakeSample>>();
        while (buffer.TryRead(out var item))
        {
            items.Add(item);
        }

        return items;
    }

    [Fact]
    public async Task Complete_lets_readers_drain_remaining_samples_then_stop()
    {
        await using var buffer = CreateBuffer(capacity: 10);
        var recordingId = Guid.NewGuid();
        buffer.TryWrite(FakeSample.Create(recordingId, 0));
        buffer.TryWrite(FakeSample.Create(recordingId, 1));

        buffer.Complete();

        (await buffer.WaitToReadAsync()).ShouldBeTrue();
        buffer.TryRead(out _).ShouldBeTrue();
        (await buffer.WaitToReadAsync()).ShouldBeTrue();
        buffer.TryRead(out _).ShouldBeTrue();

        (await buffer.WaitToReadAsync()).ShouldBeFalse();
        buffer.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task TryWrite_after_Complete_is_dropped()
    {
        await using var buffer = CreateBuffer(capacity: 10);
        buffer.Complete();

        buffer.TryWrite(FakeSample.Create(Guid.NewGuid(), 0)).ShouldBeFalse();
        buffer.Metrics.TotalDropped.ShouldBe(1);
    }
}
