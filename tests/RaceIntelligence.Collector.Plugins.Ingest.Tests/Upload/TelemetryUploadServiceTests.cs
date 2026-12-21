using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Polly.CircuitBreaker;
using RaceIntelligence.Collector.Plugins.Ingest.Buffering;
using RaceIntelligence.Collector.Plugins.Ingest.Tests.Support;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using RaceIntelligence.RaceRoom.Telemetry;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Upload;

public class TelemetryUploadServiceTests
{
    private static ChannelTelemetryBuffer CreateBuffer() =>
        new(capacity: 1_000, BoundedChannelFullMode.Wait, NullLogger<ChannelTelemetryBuffer>.Instance);

    [Fact]
    public async Task A_batch_under_size_flushes_once_MaxBatchAge_elapses_on_the_fake_clock()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 500,
            MaxBatchAge = TimeSpan.FromSeconds(2),
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient();
        var service = new TelemetryUploadService(buffer, ingestClient, ingestOptions, timeProvider, NullLogger<TelemetryUploadService>.Instance);

        var sessionId = Guid.NewGuid();
        await service.StartAsync(cts.Token);
        try
        {
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 0));
            await WaitUntilAsync(() => buffer.Metrics.TotalRead > 0, cts.Token);

            // Safe without any sleep: one sample is far under MaxBatchSize, and the only other
            // trigger is batch age on a clock that does not move unless this test moves it.
            ingestClient.UploadedBatches.ShouldBeEmpty();

            // Advance in a loop rather than once: a single Advance is a no-op if the background
            // loop has not registered its age-timeout wait yet, which is the race the old
            // Task.Delay(250) was papering over.
            await AdvanceUntilAsync(timeProvider, TimeSpan.FromSeconds(2), () => ingestClient.UploadedBatches.Count > 0, cts.Token);
        }
        finally
        {
            await service.StopAsync(cts.Token);
        }

        var batch = ingestClient.UploadedBatches.ShouldHaveSingleItem();
        batch.SessionId.ShouldBe(sessionId);
        batch.Samples.ShouldHaveSingleItem().SequenceNumber.ShouldBe(0);
    }

    [Fact]
    public async Task A_batch_flushes_once_MaxBatchSize_is_reached_without_waiting_for_MaxBatchAge()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 3,
            MaxBatchAge = TimeSpan.FromMinutes(10), // deliberately long: the clock is never advanced.
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient();
        var service = new TelemetryUploadService(buffer, ingestClient, ingestOptions, timeProvider, NullLogger<TelemetryUploadService>.Instance);

        var sessionId = Guid.NewGuid();
        await service.StartAsync(cts.Token);
        try
        {
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 0));
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 1));
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 2));

            await WaitUntilAsync(() => ingestClient.UploadedBatches.Count > 0, cts.Token);
        }
        finally
        {
            await service.StopAsync(cts.Token);
        }

        var batch = ingestClient.UploadedBatches.ShouldHaveSingleItem();
        batch.SessionId.ShouldBe(sessionId);
        batch.Samples.Count.ShouldBe(3);
        batch.FirstSequenceNumber.ShouldBe(0);
        batch.LastSequenceNumber.ShouldBe(2);
    }

    [Fact]
    public async Task A_new_sessions_sample_flushes_the_previous_sessions_open_batch_immediately()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 500,
            MaxBatchAge = TimeSpan.FromMinutes(10),
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient();
        var service = new TelemetryUploadService(buffer, ingestClient, ingestOptions, timeProvider, NullLogger<TelemetryUploadService>.Instance);

        var firstSessionId = Guid.NewGuid();
        var secondSessionId = Guid.NewGuid();
        await service.StartAsync(cts.Token);
        try
        {
            buffer.TryWrite(TelemetrySampleFactory.Create(firstSessionId, 0));
            await WaitUntilAsync(() => buffer.Metrics.TotalRead > 0, cts.Token);

            buffer.TryWrite(TelemetrySampleFactory.Create(secondSessionId, 0));

            // The boundary flush is synchronous within the drain loop, so by the time a batch has
            // been uploaded at all, it must be the first session's — assert before stopping the
            // service, since StopAsync's own best-effort shutdown flush would also (correctly)
            // upload the second session's still-open one-sample batch and muddy this assertion.
            await WaitUntilAsync(() => ingestClient.UploadedBatches.Count > 0, cts.Token);
            var firstBatch = ingestClient.UploadedBatches.ShouldHaveSingleItem();
            firstBatch.SessionId.ShouldBe(firstSessionId);
            firstBatch.Samples.ShouldHaveSingleItem();
        }
        finally
        {
            await service.StopAsync(cts.Token);
        }
    }

    [Fact]
    public async Task A_permanently_rejected_batch_is_logged_and_does_not_block_the_next_batch()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 2,
            MaxBatchAge = TimeSpan.FromMinutes(10),
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient { FailUploadsWith = new HttpRequestException("Invalid batch", null, HttpStatusCode.BadRequest) };
        var logger = new CapturingLogger<TelemetryUploadService>();
        var service = new TelemetryUploadService(buffer, ingestClient, ingestOptions, timeProvider, logger);

        var sessionId = Guid.NewGuid();
        await service.StartAsync(cts.Token);
        try
        {
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 0));
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 1));

            await WaitUntilAsync(() => ingestClient.FailedUploadAttempts.Count > 0, cts.Token);

            // Discarded, not re-queued: re-queuing would reorder these behind samples read after
            // them, and the buffer may already be full again by now.
            buffer.Metrics.CurrentDepth.ShouldBe(0);

            // ...and the service must still be running, so a later batch still uploads.
            ingestClient.FailUploadsWith = null;
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 2));
            buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 3));

            await WaitUntilAsync(() => ingestClient.UploadedBatches.Count > 0, cts.Token);
        }
        finally
        {
            await service.StopAsync(cts.Token);
        }

        ingestClient.FailedUploadAttempts.ShouldHaveSingleItem().Samples.Count.ShouldBe(2);
        ingestClient.UploadedBatches.ShouldHaveSingleItem().Samples.Select(s => s.SequenceNumber).ShouldBe([2L, 3L]);

        var error = logger.Entries.Where(entry => entry.Level == LogLevel.Error).ShouldHaveSingleItem();
        error.Exception.ShouldBeOfType<HttpRequestException>();
        error.Message.ShouldContain(sessionId.ToString());
    }

    [Fact]
    public async Task Shutdown_uploads_the_still_open_batch_instead_of_dropping_it()
    {
        // The final flush is the difference between "the last few seconds of a session are stored"
        // and "they are lost every single time the collector stops". Asserting it directly, rather
        // than arranging assertions to avoid it.
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 500, // never reached
            MaxBatchAge = TimeSpan.FromMinutes(10), // never reached: the clock is never advanced
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient();
        var service = new TelemetryUploadService(
            buffer, ingestClient, ingestOptions, timeProvider, NullLogger<TelemetryUploadService>.Instance);

        var sessionId = Guid.NewGuid();
        await service.StartAsync(cts.Token);

        buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 0));
        buffer.TryWrite(TelemetrySampleFactory.Create(sessionId, 1));
        await WaitUntilAsync(() => buffer.Metrics.TotalRead == 2, cts.Token);

        ingestClient.UploadedBatches.ShouldBeEmpty("neither the size nor the age trigger has fired.");

        await service.StopAsync(cts.Token);

        var batch = ingestClient.UploadedBatches.ShouldHaveSingleItem();
        batch.SessionId.ShouldBe(sessionId);
        batch.Samples.Select(s => s.SequenceNumber).ShouldBe([0L, 1L]);
    }

    [Fact]
    public async Task A_permanently_rejected_shutdown_flush_is_logged_rather_than_swallowed()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        var timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var ingestOptions = Options.Create(new IngestOptions
        {
            BaseUrl = "https://localhost/",
            ApiKey = "key",
            MaxBatchSize = 500,
            MaxBatchAge = TimeSpan.FromMinutes(10),
        });

        await using var buffer = CreateBuffer();
        var ingestClient = new RecordingIngestClient { FailUploadsWith = new HttpRequestException("Invalid batch", null, HttpStatusCode.BadRequest) };
        var logger = new CapturingLogger<TelemetryUploadService>();
        var service = new TelemetryUploadService(buffer, ingestClient, ingestOptions, timeProvider, logger);

        await service.StartAsync(cts.Token);
        buffer.TryWrite(TelemetrySampleFactory.Create(Guid.NewGuid(), 0));
        await WaitUntilAsync(() => buffer.Metrics.TotalRead == 1, cts.Token);

        await service.StopAsync(cts.Token);

        ingestClient.FailedUploadAttempts.ShouldHaveSingleItem();
        logger.Entries.ShouldContain(entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Open_circuit_holds_the_backlog_and_retries_batch_lap_and_end_in_order()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var clock = new FakeTimeProvider();
        var log = new List<string>();
        var attempts = new List<TelemetryBatchRequest>();
        var laps = 0;
        var ends = 0;
        var client = new RecordingIngestClient(log)
        {
            OnUpload = (batch, _) =>
            {
                attempts.Add(batch);
                return attempts.Count switch
                {
                    1 => Task.FromException(new BrokenCircuitException()),
                    2 => Task.FromException(new HttpRequestException("Unavailable", null, HttpStatusCode.ServiceUnavailable)),
                    _ => Task.CompletedTask,
                };
            },
            OnLap = _ => ++laps == 1 ? Task.FromException(new BrokenCircuitException()) : Task.CompletedTask,
            OnUpdate = _ => ++ends == 1 ? Task.FromException(new BrokenCircuitException()) : Task.CompletedTask,
        };
        await using var buffer = CreateBuffer();
        var logger = new CapturingLogger<TelemetryUploadService>();
        using var service = new TelemetryUploadService(buffer, client,
            Options.Create(new IngestOptions { MaxBatchSize = 2 }), clock, logger);
        var observer = new IngestObserver(buffer, NullLogger<IngestObserver>.Instance);
        var id = Guid.NewGuid();
        await observer.OnSessionStartedAsync(SessionInfoFactory.Create(id), ct);
        var first = TelemetrySampleFactory.Create(id, 1);
        observer.OnSample(first, ct);
        observer.OnSlowChannels(first, [new OperatingWindow(Corner.FrontLeft, 1, 90, 70, 110, null, null, null)]);
        observer.OnSample(TelemetrySampleFactory.Create(id, 2), ct);
        await observer.OnLapCompletedAsync(new LapInfo { SessionId = id, LapNumber = 1 }, ct);
        observer.OnSample(TelemetrySampleFactory.Create(id, 3), ct);
        await observer.OnSessionEndedAsync(id, clock.GetUtcNow(), ct);
        observer.OnSampleStreamCompleted();

        await service.StartAsync(ct);
        await WaitUntilAsync(() => logger.Entries.Count > 0, ct);
        buffer.Metrics.CurrentDepth.ShouldBe(3);
        await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(1), () => service.ExecuteTask!.IsCompleted, ct);
        await service.StopAsync(ct);

        attempts.Count.ShouldBe(4);
        attempts[1].ShouldBeSameAs(attempts[0]);
        attempts[2].ShouldBeSameAs(attempts[0]);
        client.UploadedBatches.SelectMany(b => b.Samples).Select(s => s.SequenceNumber).ShouldBe([1L, 2L, 3L]);
        client.UploadedBatches[0].OperatingWindows.ShouldHaveSingleItem().Compound.ShouldBe(1);
        log.ShouldBe([$"CreateSession:{id}", $"UploadBatch:{id}:2", $"UploadBatch:{id}:2",
            $"UploadBatch:{id}:2", $"RecordLap:{id}:1", $"RecordLap:{id}:1", $"UploadBatch:{id}:1",
            $"UpdateSession:{id}", $"UpdateSession:{id}"]);
        logger.Entries.ShouldNotContain(e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Repeated_500s_skip_only_the_failed_batch_and_circuit_breaks_do_not_consume_its_retries()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var clock = new FakeTimeProvider();
        var attempts = 0;
        var client = new RecordingIngestClient
        {
            OnUpload = (batch, _) =>
            {
                if (batch.FirstSequenceNumber != 1)
                {
                    return Task.CompletedTask;
                }

                return ++attempts switch
                {
                    2 => Task.FromException(new BrokenCircuitException()),
                    3 => Task.FromException(new TaskCanceledException("HTTP timeout")),
                    _ => Task.FromException(new HttpRequestException("Server error", null, HttpStatusCode.InternalServerError)),
                };
            },
        };
        var logger = new CapturingLogger<TelemetryUploadService>();
        await using var buffer = CreateBuffer();
        using var service = new TelemetryUploadService(buffer, client,
            Options.Create(new IngestOptions { MaxBatchSize = 1 }), clock, logger);
        var id = Guid.NewGuid();
        buffer.TryWrite(TelemetrySampleFactory.Create(id, 1), ct);
        buffer.TryWrite(TelemetrySampleFactory.Create(id, 2), ct);
        buffer.Complete();
        await service.StartAsync(ct);
        await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(30), () => service.ExecuteTask!.IsCompleted, ct);
        await service.StopAsync(ct);

        attempts.ShouldBe(8);
        logger.Entries.Where(e => e.Level == LogLevel.Error).ShouldHaveSingleItem();
        client.UploadedBatches.ShouldHaveSingleItem().FirstSequenceNumber.ShouldBe(2);
    }

    [Fact]
    public async Task Repeated_500s_on_registration_lap_and_end_do_not_block_later_sessions()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var clock = new FakeTimeProvider();
        var rejected = SessionInfoFactory.Create();
        var summariesFail = SessionInfoFactory.Create();
        var healthy = SessionInfoFactory.Create();
        static Task ServerError() =>
            Task.FromException(new HttpRequestException("Server error", null, HttpStatusCode.InternalServerError));
        var client = new RecordingIngestClient
        {
            OnCreate = (request, _) => request.SessionId == rejected.SessionId ? ServerError() : Task.CompletedTask,
            OnLap = _ => ServerError(),
            OnUpdate = _ => ServerError(),
        };
        var logger = new CapturingLogger<TelemetryUploadService>();
        await using var buffer = CreateBuffer();
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()), clock, logger);
        var observer = new IngestObserver(buffer, NullLogger<IngestObserver>.Instance);
        foreach (var session in new[] { rejected, summariesFail, healthy })
        {
            var id = session.SessionId;
            await observer.OnSessionStartedAsync(session, ct);
            observer.OnSample(TelemetrySampleFactory.Create(id), ct);
            if (session != healthy)
            {
                await observer.OnLapCompletedAsync(new LapInfo { SessionId = id, LapNumber = 1 }, ct);
                await observer.OnSessionEndedAsync(id, clock.GetUtcNow(), ct);
            }
        }

        observer.OnSampleStreamCompleted();
        await service.StartAsync(ct);
        await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(30), () => service.ExecuteTask!.IsCompleted, ct);
        await service.StopAsync(ct);

        client.CreatedSessions.Count(s => s.SessionId == rejected.SessionId).ShouldBe(6);
        client.RecordedLaps.Select(l => l.SessionId).ShouldBe(Enumerable.Repeat(summariesFail.SessionId, 6));
        client.UpdatedSessions.Select(s => s.SessionId).ShouldBe(Enumerable.Repeat(summariesFail.SessionId, 6));
        client.UploadedBatches.Select(b => b.SessionId).ShouldBe([summariesFail.SessionId, healthy.SessionId]);
        logger.Entries.Count(e => e.Level == LogLevel.Error).ShouldBe(3);
    }

    [Fact]
    public async Task Shutdown_during_backoff_identifies_the_unconfirmed_lap_and_cancels_the_retry()
    {
        var ct = TestContext.Current.CancellationToken;
        var client = new RecordingIngestClient { OnLap = _ => Task.FromException(new BrokenCircuitException()) };
        var logger = new CapturingLogger<TelemetryUploadService>();
        await using var buffer = CreateBuffer();
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()),
            new FakeTimeProvider(), logger);
        var id = Guid.NewGuid();
        buffer.TryWrite(new LapInfo { SessionId = id, LapNumber = 1 }, ct);
        buffer.TryWrite(TelemetrySampleFactory.Create(id, 2), ct);
        await service.StartAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await WaitUntilAsync(() => logger.Entries.Count > 0, timeout.Token);
        await service.StopAsync(new CancellationToken(canceled: true));
        await Task.WhenAny(service.ExecuteTask!).WaitAsync(timeout.Token);

        service.ExecuteTask!.IsCanceled.ShouldBeTrue();
        logger.Entries.Last().Message.ShouldContain("1 queued");
        logger.Entries.Last().Message.ShouldContain("lap summary");
        client.RecordedLaps.ShouldHaveSingleItem();
        client.UploadedBatches.ShouldBeEmpty();
    }

    [Fact]
    public async Task Shutdown_timeout_reports_an_in_flight_batch_even_when_the_queue_is_empty()
    {
        var ct = TestContext.Current.CancellationToken;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new RecordingIngestClient
        {
            OnUpload = (_, token) =>
            {
                entered.SetResult();
                return Task.Delay(Timeout.Infinite, token);
            },
        };
        await using var buffer = CreateBuffer();
        var logger = new CapturingLogger<TelemetryUploadService>();
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()),
            new FakeTimeProvider(), logger);
        var id = Guid.NewGuid();
        for (int i = 0; i < 500; i++)
        {
            buffer.TryWrite(TelemetrySampleFactory.Create(id, i), ct);
        }

        await service.StartAsync(ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
        using var deadline = new CancellationTokenSource();
        await deadline.CancelAsync();
        await service.StopAsync(deadline.Token);
        await Task.WhenAny(service.ExecuteTask!).WaitAsync(TimeSpan.FromSeconds(5), ct);

        var warning = logger.Entries.Single(e => e.Level == LogLevel.Warning);
        warning.Message.ShouldContain("0 queued");
        warning.Message.ShouldContain("500 samples");
        warning.Message.ShouldContain(id.ToString());
    }

    [Fact]
    public async Task Registration_retries_before_dependent_work_and_drains_in_capture_order()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var clock = new FakeTimeProvider();
        var log = new List<string>();
        var attempts = 0;
        var client = new RecordingIngestClient(log)
        {
            OnCreate = (_, _) => ++attempts == 1
                ? Task.FromException(new HttpRequestException("Temporary outage"))
                : Task.CompletedTask,
        };
        await using var buffer = CreateBuffer();
        var observer = new IngestObserver(buffer, NullLogger<IngestObserver>.Instance);
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()),
            clock, NullLogger<TelemetryUploadService>.Instance);
        var session = SessionInfoFactory.Create();
        var id = session.SessionId;
        await observer.OnSessionStartedAsync(session, ct);
        observer.OnSample(TelemetrySampleFactory.Create(id, 1), ct);
        await observer.OnLapCompletedAsync(new LapInfo { SessionId = id, LapNumber = 1 }, ct);
        await observer.OnSessionEndedAsync(id, clock.GetUtcNow(), ct);
        observer.OnSampleStreamCompleted();

        await service.StartAsync(ct);
        await AdvanceUntilAsync(clock, TimeSpan.FromSeconds(1), () => service.ExecuteTask!.IsCompleted, ct);
        await service.StopAsync(ct);

        client.CreatedSessions.Count.ShouldBe(2);
        client.CreatedSessions[0].ShouldBeSameAs(client.CreatedSessions[1]);
        log.ShouldBe([$"CreateSession:{id}", $"CreateSession:{id}", $"UploadBatch:{id}:1",
            $"RecordLap:{id}:1", $"UpdateSession:{id}"]);
    }

    [Fact]
    public async Task Permanent_registration_failure_skips_only_that_session()
    {
        var ct = TestContext.Current.CancellationToken;
        var bad = SessionInfoFactory.Create();
        var good = SessionInfoFactory.Create();
        var client = new RecordingIngestClient
        {
            OnCreate = (request, _) => request.SessionId == bad.SessionId
                ? Task.FromException(new HttpRequestException("Rejected", null, System.Net.HttpStatusCode.BadRequest))
                : Task.CompletedTask,
        };
        await using var buffer = CreateBuffer();
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()),
            TimeProvider.System, NullLogger<TelemetryUploadService>.Instance);
        foreach (var session in new[] { bad, good })
        {
            buffer.TryWrite(session, ct);
            buffer.TryWrite(TelemetrySampleFactory.Create(session.SessionId, 0), ct);
        }

        await service.StartAsync(ct);
        await service.StopAsync(ct);
        client.CreatedSessions.Count.ShouldBe(2);
        client.UploadedBatches.ShouldHaveSingleItem().SessionId.ShouldBe(good.SessionId);
    }

    [Fact]
    public async Task Blocked_lap_upload_allows_further_samples_and_preserves_session_windows()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new RecordingIngestClient
        {
            OnLap = token =>
            {
                entered.SetResult();
                return release.Task.WaitAsync(token);
            },
        };
        await using var buffer = CreateBuffer();
        using var service = new TelemetryUploadService(buffer, client, Options.Create(new IngestOptions()),
            TimeProvider.System, NullLogger<TelemetryUploadService>.Instance);
        var observer = new IngestObserver(buffer, NullLogger<IngestObserver>.Instance);
        var first = SessionInfoFactory.Create();
        var second = SessionInfoFactory.Create();
        var windows = new[] { new OperatingWindow(Corner.FrontLeft, 1, 90, 70, 110, null, null, null) };

        await service.StartAsync(ct);
        await observer.OnSessionStartedAsync(first, ct);
        await observer.OnLapCompletedAsync(new LapInfo { SessionId = first.SessionId, LapNumber = 1 }, ct);
        await entered.Task.WaitAsync(ct);
        foreach (var session in new[] { first, second })
        {
            var sample = TelemetrySampleFactory.Create(session.SessionId, 1);
            observer.OnSample(sample, ct);
            observer.OnSlowChannels(sample, windows);
            windows[0] = windows[0] with { Compound = 2 };
            await observer.OnSessionEndedAsync(session.SessionId, DateTimeOffset.UtcNow, ct);
            if (session == first)
            {
                await observer.OnSessionStartedAsync(second, ct);
            }
        }

        client.UploadedBatches.ShouldBeEmpty();
        release.SetResult();
        await service.StopAsync(ct);
        client.UploadedBatches.Select(b => b.SessionId).ShouldBe([first.SessionId, second.SessionId]);
        client.UploadedBatches[0].OperatingWindows.ShouldHaveSingleItem().Compound.ShouldBe(1);
        client.UploadedBatches[1].OperatingWindows.ShouldHaveSingleItem().Compound.ShouldBe(2);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(10, cancellationToken);
        }
    }

    /// <summary>
    /// Steps a <see cref="FakeTimeProvider"/> forward until <paramref name="condition"/> holds. A
    /// single Advance is not enough on its own: it does nothing if the code under test has not
    /// registered its timer yet, and the fake clock never moves by itself.
    /// </summary>
    private static async Task AdvanceUntilAsync(FakeTimeProvider timeProvider, TimeSpan step, Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
        {
            cancellationToken.ThrowIfCancellationRequested();
            timeProvider.Advance(step);
            await Task.Delay(5, cancellationToken);
        }
    }
}
