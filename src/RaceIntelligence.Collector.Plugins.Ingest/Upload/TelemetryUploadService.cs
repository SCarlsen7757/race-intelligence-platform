using System.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RaceIntelligence.Collector.Abstractions.Buffering;
using RaceIntelligence.Collector.Abstractions.Telemetry;
using RaceIntelligence.Collector.Plugins.Ingest.Mapping;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest.Upload;

/// <summary>One reader orders session registration, samples, laps and completion off the poll loop.</summary>
public sealed class TelemetryUploadService(
    ITelemetryBuffer buffer,
    IIngestClient ingestClient,
    IOptions<IngestOptions> options,
    TimeProvider timeProvider,
    ILogger<TelemetryUploadService> logger) : BackgroundService
{
    private readonly List<RaceRoomTelemetrySample> _samples = [with(options.Value.MaxBatchSize)];
    private readonly Dictionary<(Corner, int?), OperatingWindow> _windows = [];
    private Guid? _sessionId;
    private bool _registrationRejected;
    private bool _newWindows;
    private CancellationTokenSource? _deadline;

    // A repeatable 500 can be specific to the payload. Allow another 1+2+4+8+16 seconds
    // of backoff beyond the HTTP policy, without spending that budget on connectivity failures.
    private const int MaxInternalServerErrorRetries = 5;

    // StopAsync runs concurrently with the reader. Publish a snapshot instead of inspecting
    // its mutable batch from the shutdown thread.
    private sealed record PendingWrite(string Operation, Guid SessionId, int Samples = 0, int Windows = 0);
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
                "Archive drain timed out with {Count} queued items. Unconfirmed write: {Operation} for {SessionId}, {Samples} samples and {Windows} operating windows.",
                buffer.Metrics.CurrentDepth, pending?.Operation ?? "none", pending?.SessionId,
                pending?.Samples ?? 0, pending?.Windows ?? 0);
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

            await FlushAsync(stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            _deadline?.Dispose();
        }
    }

    private async Task ProcessAsync(ArchiveItem item, CancellationToken ct)
    {
        var id = item switch
        {
            SessionInfo session => session.SessionId,
            LapInfo lap => lap.SessionId,
            SessionEnded end => end.SessionId,
            SlowChannelsUpdated slow => slow.Sample.SessionId,
            RaceRoomTelemetrySample sample => sample.SessionId,
            null => throw new InvalidOperationException("Empty archive item."),
        };

        if (_sessionId != id)
        {
            await FlushAsync(ct).ConfigureAwait(false);
            _windows.Clear();
            _newWindows = false;
            _sessionId = id;
            _registrationRejected = false;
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
            case RaceRoomTelemetrySample sample:
                _samples.Add(sample);
                if (_samples.Count >= options.Value.MaxBatchSize)
                {
                    await FlushAsync(ct).ConfigureAwait(false);
                    return;
                }
                break;
            case SlowChannelsUpdated slow:
                // Keep the first reading for each compound, even if a pit stop falls inside
                // one batch. The keys live only until the next session boundary.
                foreach (var window in slow.OperatingWindows)
                {
                    _newWindows |= _windows.TryAdd((window.Corner, window.Compound), window);
                }
                break;
            case LapInfo lap:
                await FlushAsync(ct).ConfigureAwait(false);
                await SendAsync(new("lap summary", id), () => ingestClient.RecordLapAsync(id,
                    CollectorRequestMapper.ToLapCompletedRequest(lap), ct), ct).ConfigureAwait(false);
                return;
            case SessionEnded end:
                await FlushAsync(ct).ConfigureAwait(false);
                await SendAsync(new("session end", id), () => ingestClient.UpdateSessionAsync(id,
                    CollectorRequestMapper.ToSessionEndedRequest(end.OccurredAtUtc), ct), ct).ConfigureAwait(false);
                _windows.Clear();
                _newWindows = false;
                _sessionId = null;
                return;
        }

        if (_deadline is null && (_samples.Count > 0 || _newWindows))
        {
            _deadline = new CancellationTokenSource(options.Value.MaxBatchAge, timeProvider);
        }
    }

    // These writes are idempotent. Hold the current one across transient failures (including
    // an open HTTP circuit) so later items cannot overtake it or drain into the same outage.
    private async Task<bool> SendAsync(PendingWrite write, Func<Task> send, CancellationToken ct)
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
            logger.LogError(ex, "Archive write failed for {SessionId}. Skipping {Operation} ({Samples} samples, {Windows} operating windows).",
                write.SessionId, write.Operation, write.Samples, write.Windows);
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

    private async Task FlushAsync(CancellationToken ct)
    {
        _deadline?.Dispose();
        _deadline = null;
        if (_sessionId is not { } id || (_samples.Count == 0 && !_newWindows))
        {
            return;
        }

        var request = new TelemetryBatchRequest(
            SchemaVersion.Current, id,
            _samples.Count == 0 ? 0 : _samples[0].SequenceNumber,
            _samples.Count == 0 ? 0 : _samples[^1].SequenceNumber,
            [.. _samples], [.. _windows.Values]);

        var write = new PendingWrite("telemetry batch", id, request.Samples.Count, request.OperatingWindows.Count);
        await SendAsync(write, async () =>
        {
            var result = await ingestClient.UploadTelemetryBatchAsync(id, request, ct).ConfigureAwait(false);
            logger.LogDebug("Session {SessionId}: {Accepted} accepted, {Duplicates} duplicates.",
                id, result.Accepted, result.Duplicates);
        }, ct).ConfigureAwait(false);

        _newWindows = false;
        _samples.Clear();
    }
}
