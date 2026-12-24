using System.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins.Ingest.Mapping;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest.Upload;

/// <summary>One reader orders session registration, samples, laps and completion off the poll loop.</summary>
public sealed class TelemetryUploadService<TSample>(
    ITelemetryBuffer<TSample> buffer,
    IIngestClient ingestClient,
    IOptions<IngestOptions> options,
    TimeProvider timeProvider,
    ILogger<TelemetryUploadService<TSample>> logger) : BackgroundService
    where TSample : class, ITelemetrySample
{
    private readonly List<TSample> _samples = [with(options.Value.MaxBatchSize)];
    private readonly List<SessionTiming> _timing = [];
    private Guid? _sessionId;
    private bool _registrationRejected;
    private bool _timingRejected;
    private int _timingFailures;
    private CancellationTokenSource? _deadline;

    // A repeatable 500 can be specific to the payload. Allow another 1+2+4+8+16 seconds
    // of backoff beyond the HTTP policy, without spending that budget on connectivity failures.
    private const int MaxInternalServerErrorRetries = 5;

    // A backlog after an outage can hold much more timing than samples to flush it with.
    private const int MaxTimingBatchSize = 60;

    // In a row, with samples stored between them.
    private const int MaxTimingFailures = 3;

    // StopAsync runs concurrently with the reader. Publish a snapshot instead of inspecting
    // its mutable batch from the shutdown thread.
    private sealed record PendingWrite(string Operation, Guid SessionId, int Samples = 0);
    private volatile PendingWrite? _pendingWrite;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        buffer.Complete();
        // Let the reader consume the tail before BackgroundService cancels it. A persistent
        // outage must still respect the host's shutdown deadline.
        using var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        drain.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            if (ExecuteTask is { } worker)
            {
                await worker.WaitAsync(drain.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested)
        {
            var pending = _pendingWrite;
            logger.LogWarning(
                "Archive drain timed out with {Count} queued items. Unconfirmed write: {Operation} for {SessionId}, {Samples} samples.",
                buffer.Metrics.CurrentDepth, pending?.Operation ?? "none", pending?.SessionId,
                pending?.Samples ?? 0);
        }
        finally
        {
            await base.StopAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                if (_deadline?.IsCancellationRequested == true)
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                }

                if (buffer.TryRead(out var item))
                {
                    await ProcessAsync(item, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    if (!await buffer.WaitToReadAsync(_deadline?.Token ?? stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && _deadline?.IsCancellationRequested == true)
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                }
            }

            await FlushSessionAsync(stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            _deadline?.Dispose();
        }
    }

    private async Task ProcessAsync(ArchiveItem<TSample> item, CancellationToken ct)
    {
        var id = item switch
        {
            SessionInfo session => session.SessionId,
            LapInfo lap => lap.SessionId,
            SessionEnded end => end.SessionId,
            TSample sample => sample.SessionId,
            SessionTiming timing => timing.SessionId,
            null => throw new InvalidOperationException("Empty archive item."),
        };

        if (_sessionId != id)
        {
            await FlushSessionAsync(ct).ConfigureAwait(false);
            _sessionId = id;
            _registrationRejected = false;
            _timingRejected = false;
            _timingFailures = 0;
        }

        if (item is SessionInfo start)
        {
            SessionCreateRequest? request = null;
            _registrationRejected = !await SendAsync(new("registration", id),
                () => ingestClient.CreateSessionAsync(request ??= CollectorRequestMapper.ToSessionCreateRequest(start), ct),
                ct).ConfigureAwait(false);
            return;
        }

        if (_registrationRejected)
        {
            return;
        }

        switch (item)
        {
            case TSample sample:
                _samples.Add(sample);
                if (_samples.Count >= options.Value.MaxBatchSize)
                {
                    await FlushAsync(ct).ConfigureAwait(false);
                    return;
                }
                break;
            case SessionTiming timing when !_timingRejected:
                _timing.Add(timing);
                if (_timing.Count >= MaxTimingBatchSize)
                {
                    await FlushAsync(ct).ConfigureAwait(false);
                    return;
                }
                break;
            case LapInfo lap:
                await FlushAsync(ct).ConfigureAwait(false);
                await SendAsync(new("lap summary", id), () => ingestClient.RecordLapAsync(id,
                    CollectorRequestMapper.ToLapCompletedRequest(lap), ct), ct).ConfigureAwait(false);
                return;
            case SessionEnded end:
                await FlushSessionAsync(ct).ConfigureAwait(false);
                await SendAsync(new("session end", id), () => ingestClient.UpdateSessionAsync(id,
                    CollectorRequestMapper.ToSessionEndedRequest(end.OccurredAtUtc), ct), ct).ConfigureAwait(false);
                _sessionId = null;
                return;
        }

        if (_deadline is null && (_samples.Count > 0 || _timing.Count > 0))
        {
            _deadline = new CancellationTokenSource(options.Value.MaxBatchAge, timeProvider);
        }
    }

    // These writes are idempotent. Hold the current one across transient failures (including
    // an open HTTP circuit) so later items cannot overtake it or drain into the same outage.
    private async Task<bool> SendAsync(
        PendingWrite write, Func<Task> send, CancellationToken ct)
    {
        _pendingWrite = write;
        var seconds = 1;
        var serverErrors = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await send().ConfigureAwait(false);
                    return true;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && IsTransient(ex))
                {
                    if (ex is HttpRequestException { StatusCode: HttpStatusCode.InternalServerError }
                        && ++serverErrors > MaxInternalServerErrorRetries)
                    {
                        throw;
                    }

                    logger.LogWarning(ex, "Retrying {Operation} for {SessionId} in {Delay}s.",
                        write.Operation, write.SessionId, seconds);
                    await Task.Delay(TimeSpan.FromSeconds(seconds), timeProvider, ct).ConfigureAwait(false);
                    seconds = Math.Min(30, seconds * 2);
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Archive write failed for {SessionId}. Skipping {Operation} ({Samples} samples).",
                write.SessionId, write.Operation, write.Samples);
            return false;
        }
        finally
        {
            _pendingWrite = null;
        }
    }

    private static bool IsTransient(Exception error) => error switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotImplemented or HttpStatusCode.HttpVersionNotSupported } => false,
        HttpRequestException http => http.StatusCode is null or HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError,
        TimeoutException or OperationCanceledException or Polly.ExecutionRejectedException => true,
        _ => false,
    };

    /// <summary>Leaves nothing for a later flush, because this session gets none.</summary>
    private async Task FlushSessionAsync(CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        while (_sessionId is { } id && _timing.Count > 0)
        {
            await SendTimingAsync(id, ct).ConfigureAwait(false);
        }
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        _deadline?.Dispose();
        _deadline = null;
        if (_sessionId is not { } id)
        {
            return;
        }

        // The driver's own samples first. They must not wait for the timing.
        if (_samples.Count > 0)
        {
            await SendSamplesAsync(id, ct).ConfigureAwait(false);
        }

        if (_timing.Count > 0)
        {
            await SendTimingAsync(id, ct).ConfigureAwait(false);
        }
    }

    private async Task SendTimingAsync(Guid id, CancellationToken ct)
    {
        var request = new TimingBatchRequest(
            SchemaVersion.Current,
            id,
            [.. _timing.SelectMany(timing => timing.Entries).DistinctBy(entry => entry.EntryNumber)],
            [.. _timing.Select(timing => timing.Snapshot)]);

        // The samples have just been stored, so an error here is about the timing. Waiting for it would
        // hold up the samples, so it is tried again after the next ones instead.
        _pendingWrite = new("timing of all cars", id);
        try
        {
            await ingestClient.UploadTimingBatchAsync(id, request, ct).ConfigureAwait(false);
            _timing.Clear();
            _timingFailures = 0;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
            && IsTransient(ex) && ++_timingFailures < MaxTimingFailures)
        {
            logger.LogWarning(ex, "Could not store the timing of all cars for {SessionId}. Trying again after the next samples.", id);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not store the timing of all cars for {SessionId}. Leaving it out for the rest of the session.", id);
            _timingRejected = true;
            _timing.Clear();
        }
        finally
        {
            _pendingWrite = null;
        }
    }

    private async Task SendSamplesAsync(Guid id, CancellationToken ct)
    {
        var request = new TelemetryBatchRequest<TSample>(SchemaVersion.Current, id, [.. _samples]);

        var write = new PendingWrite("telemetry batch", id, request.Samples.Count);
        await SendAsync(write, async () =>
        {
            var result = await ingestClient.UploadTelemetryBatchAsync(id, request, ct).ConfigureAwait(false);
            logger.LogDebug("Session {SessionId}: {Accepted} accepted, {Duplicates} duplicates.",
                id, result.Accepted, result.Duplicates);
        }, ct).ConfigureAwait(false);

        _samples.Clear();
    }
}
