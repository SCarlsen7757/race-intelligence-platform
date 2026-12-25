using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Plugins.Ingest.Buffering;
using RaceIntelligence.Collector.Plugins.Ingest.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Buffering;

public class ChannelTelemetryBufferTests
{
    private static ChannelTelemetryBuffer<FakeSample> CreateBuffer(int capacity, BoundedChannelFullMode fullMode) =>
        new(capacity, fullMode, NullLogger<ChannelTelemetryBuffer<FakeSample>>.Instance);

    [Fact]
    public async Task TryWrite_then_TryRead_round_trips_the_same_sample()
    {
        await using var buffer = CreateBuffer(capacity: 10, BoundedChannelFullMode.Wait);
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
        await using var buffer = CreateBuffer(capacity: 10, BoundedChannelFullMode.Wait);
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
        await using var buffer = CreateBuffer(capacity: 1, BoundedChannelFullMode.DropWrite);
        var timing = new SessionTiming(
            Guid.NewGuid(), [], new TimingSnapshot { SnapshotNumber = 0, CapturedAtUtc = DateTimeOffset.UnixEpoch, Cars = [] }, [], []);
        var ct = TestContext.Current.CancellationToken;
        buffer.TryWrite(timing, ct).ShouldBeTrue();

        buffer.TryWrite(timing, ct).ShouldBeFalse();
        buffer.TryWrite(timing with { IsLast = true }, ct).ShouldBeTrue();
    }

    [Fact]
    public async Task DropWrite_mode_drops_and_counts_samples_once_capacity_is_reached()
    {
        await using var buffer = CreateBuffer(capacity: 2, BoundedChannelFullMode.DropWrite);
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
    public async Task Full_default_queue_reserves_space_for_the_next_session()
    {
        var options = new IngestOptions();
        options.BufferFullMode.ShouldBe(BoundedChannelFullMode.DropWrite);
        await using var buffer = CreateBuffer(1, options.BufferFullMode);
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
        var ct = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<ChannelTelemetryBuffer<FakeSample>>();
        await using var buffer = new ChannelTelemetryBuffer<FakeSample>(1, BoundedChannelFullMode.DropWrite, logger);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var previous = Guid.NewGuid();
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }, ct).ShouldBeTrue();
        }

        var start = SessionInfoFactory.Create();
        observer.OnSessionStarted(start);
        for (int i = 0; i < 600; i++)
        {
            observer.OnSample(FakeSample.Create(start.RecordingId, i), ct);
        }

        logger.Entries.Count.ShouldBe(1);
        logger.Entries[0].Message.ShouldContain(start.RecordingId.ToString());
        buffer.Metrics.TotalDropped.ShouldBe(601);
        while (buffer.TryRead(out _)) { }
        var next = FakeSample.Create(start.RecordingId, 600);
        observer.OnSample(next, ct);
        buffer.TryRead(out var registration).ShouldBeTrue();
        registration.Value.ShouldBeSameAs(start);
        buffer.TryRead(out var sample).ShouldBeTrue();
        sample.Value.ShouldBeSameAs(next);
    }

    [Fact]
    public async Task Ending_a_session_while_registration_is_blocked_prevents_late_registration()
    {
        var ct = TestContext.Current.CancellationToken;
        var logger = new CapturingLogger<IngestObserver<FakeSample>>();
        var queueLog = new CapturingLogger<ChannelTelemetryBuffer<FakeSample>>();
        await using var buffer = new ChannelTelemetryBuffer<FakeSample>(1, BoundedChannelFullMode.DropWrite, queueLog);
        var observer = new IngestObserver<FakeSample>(buffer, logger);
        var previous = Guid.NewGuid();
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }, ct).ShouldBeTrue();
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
        observer.OnSample(late, ct);
        buffer.Metrics.CurrentDepth.ShouldBe(0);
        for (int i = 0; i < 64; i++)
        {
            buffer.TryWrite(new LapInfo { RecordingId = previous, LapNumber = i }, ct).ShouldBeTrue();
        }

        var next = SessionInfoFactory.Create();
        observer.OnSessionStarted(next);
        observer.OnSample(FakeSample.Create(next.RecordingId), ct);
        queueLog.Entries.Count.ShouldBe(2);
        queueLog.Entries[1].Message.ShouldContain(next.RecordingId.ToString());
        while (buffer.TryRead(out _)) { }
        observer.OnSample(FakeSample.Create(next.RecordingId, 1), ct);
        buffer.TryRead(out var registration).ShouldBeTrue();
        registration.Value.ShouldBeSameAs(next);
    }

    [Fact]
    public async Task Wait_mode_blocks_the_writer_until_the_reader_drains_space()
    {
        await using var buffer = CreateBuffer(capacity: 1, BoundedChannelFullMode.Wait);
        var recordingId = Guid.NewGuid();

        buffer.TryWrite(FakeSample.Create(recordingId, 0)).ShouldBeTrue();

        // The buffer is now full; a second TryWrite must block rather than drop.
        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondWrite = Task.Run(() =>
        {
            writerEntered.SetResult();
            return buffer.TryWrite(FakeSample.Create(recordingId, 1));
        });

        // Wait on the writer actually having started rather than on a fixed sleep. The short grace
        // that follows only backs the negative assertion ("it has not completed"), which cannot be
        // expressed as a signal -- it is not racing the logic to reach a positive result.
        await writerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var completedEarly = await Task.WhenAny(secondWrite, Task.Delay(TimeSpan.FromMilliseconds(100)));
        completedEarly.ShouldNotBe(secondWrite, "a full buffer in Wait mode must block the writer, not drop the sample.");
        buffer.Metrics.TotalWritten.ShouldBe(1);

        // Freeing one slot is the only thing that may release it.
        buffer.TryRead(out _).ShouldBeTrue();

        (await secondWrite.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).ShouldBeTrue();

        var metrics = buffer.Metrics;
        metrics.TotalWritten.ShouldBe(2);
        metrics.TotalDropped.ShouldBe(0);
    }

    /// <summary>The collector may be stopping, with a server that is away. Without its end a recording stays open for good.</summary>
    [Fact]
    public async Task Wait_mode_has_room_for_the_end_of_a_session_when_samples_fill_the_queue()
    {
        await using var buffer = CreateBuffer(capacity: 2, BoundedChannelFullMode.Wait);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var session = SessionInfoFactory.Create();

        await Task.Run(() =>
        {
            observer.OnSessionStarted(session);
            observer.OnSample(FakeSample.Create(session.RecordingId, 0), TestContext.Current.CancellationToken);
            observer.OnSample(FakeSample.Create(session.RecordingId, 1), TestContext.Current.CancellationToken);
            observer.OnSessionEnded(session.RecordingId, DateTimeOffset.UtcNow);
        }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        ReadAll(buffer).Select(item => item.Value?.GetType())
            .ShouldBe([typeof(SessionInfo), typeof(FakeSample), typeof(FakeSample), typeof(SessionEnded)]);
    }

    [Fact]
    public async Task The_end_of_a_session_and_its_result_get_in_when_laps_have_taken_every_place()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var buffer = CreateBuffer(capacity: 1, BoundedChannelFullMode.DropWrite);
        var observer = new IngestObserver<FakeSample>(buffer, NullLogger<IngestObserver<FakeSample>>.Instance);
        var session = SessionInfoFactory.Create();
        observer.OnSessionStarted(session);
        var standings = new SessionStandings
        {
            RecordingId = session.RecordingId,
            CapturedAtUtc = DateTimeOffset.UnixEpoch,
            Drivers = [new DriverStanding { DisplayName = "Anna", SimDriverId = "1" }],
        };
        observer.OnStandings(standings, ct);
        // Too soon after the first to be sent, so it is kept for the end.
        observer.OnStandings(standings with { CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMilliseconds(100) }, ct);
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

    [Theory]
    [InlineData(BoundedChannelFullMode.DropWrite)]
    [InlineData(BoundedChannelFullMode.Wait)]
    public async Task A_queue_that_was_full_of_laps_takes_samples_again_afterwards(BoundedChannelFullMode mode)
    {
        await using var buffer = CreateBuffer(capacity: 1, mode);
        var id = Guid.NewGuid();
        for (int round = 0; round < 3; round++)
        {
            for (int lap = 0; lap < 100; lap++)
            {
                buffer.TryWrite(new LapInfo { RecordingId = id, LapNumber = lap });
            }

            using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            buffer.TryWrite(FakeSample.Create(id, round), soon.Token).ShouldBeTrue();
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
    public async Task Complete_releases_a_writer_already_blocked_on_a_full_buffer()
    {
        // Shutdown path: the producer is parked inside a blocking TryWrite that owns its thread, so
        // it can never observe a cancellation token itself. Complete must unpark it, or the host
        // waits out its entire ShutdownTimeout.
        await using var buffer = CreateBuffer(capacity: 1, BoundedChannelFullMode.Wait);
        var recordingId = Guid.NewGuid();

        buffer.TryWrite(FakeSample.Create(recordingId, 0)).ShouldBeTrue();

        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedWrite = Task.Run(() =>
        {
            writerEntered.SetResult();
            return buffer.TryWrite(FakeSample.Create(recordingId, 1));
        });

        await writerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        buffer.Complete();

        (await blockedWrite.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken))
            .ShouldBeFalse("the unparked write did not store the sample, so it must report a drop.");
        buffer.Metrics.TotalDropped.ShouldBe(1);
    }

    [Fact]
    public async Task Cancelling_the_callers_token_releases_a_writer_blocked_on_a_full_buffer()
    {
        // The other half of the unpark contract: a caller that passes its stopping token can free
        // its own parked producer without completing the buffer, which matters because the reader
        // may still have samples to drain.
        await using var buffer = CreateBuffer(capacity: 1, BoundedChannelFullMode.Wait);
        var recordingId = Guid.NewGuid();
        using var cts = new CancellationTokenSource();

        buffer.TryWrite(FakeSample.Create(recordingId, 0)).ShouldBeTrue();

        var writerEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedWrite = Task.Run(
            () =>
            {
                writerEntered.SetResult();
                return buffer.TryWrite(FakeSample.Create(recordingId, 1), cts.Token);
            },
            TestContext.Current.CancellationToken);

        await writerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        await cts.CancelAsync();

        (await blockedWrite.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken))
            .ShouldBeFalse("the cancelled write did not store the sample, so it must report a drop.");
        buffer.Metrics.TotalDropped.ShouldBe(1);

        // The buffer itself is still usable — cancelling one write must not complete it.
        buffer.TryRead(out _).ShouldBeTrue();
        buffer.TryWrite(FakeSample.Create(recordingId, 2)).ShouldBeTrue();
    }

    [Fact]
    public async Task Complete_lets_readers_drain_remaining_samples_then_stop()
    {
        await using var buffer = CreateBuffer(capacity: 10, BoundedChannelFullMode.Wait);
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
    public async Task TryWrite_after_Complete_is_dropped_rather_than_blocking_forever()
    {
        await using var buffer = CreateBuffer(capacity: 10, BoundedChannelFullMode.Wait);
        buffer.Complete();

        var task = Task.Run(() => buffer.TryWrite(FakeSample.Create(Guid.NewGuid(), 0)));
        var completed = await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(5)));

        completed.ShouldBe(task);
        (await task).ShouldBeFalse();
        buffer.Metrics.TotalDropped.ShouldBe(1);
    }
}
