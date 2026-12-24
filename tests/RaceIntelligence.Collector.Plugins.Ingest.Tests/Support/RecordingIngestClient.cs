using RaceIntelligence.Collector.Plugins.Ingest.Upload;
using RaceIntelligence.Collector.TestSupport;
using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using Shouldly;

namespace RaceIntelligence.Collector.Plugins.Ingest.Tests.Support;

/// <summary>
/// Fake <see cref="IIngestClient"/> that records every call, optionally appending a marker to a
/// shared, ordered log so a test can assert cross-component call ordering (e.g. a session create
/// happening before the samples it covers are buffered).
/// </summary>
internal sealed class RecordingIngestClient(List<string>? sharedLog = null) : IIngestClient
{
    private readonly List<string> _log = sharedLog ?? [];

    public Func<SessionCreateRequest, CancellationToken, Task>? OnCreate { get; init; }
    public Func<CancellationToken, Task>? OnLap { get; init; }
    public Func<CancellationToken, Task>? OnUpdate { get; init; }
    public Func<TelemetryBatchRequest<FakeSample>, CancellationToken, Task>? OnUpload { get; init; }

    public List<SessionCreateRequest> CreatedSessions { get; } = [];

    public List<(Guid SessionId, SessionUpdateRequest Request)> UpdatedSessions { get; } = [];

    public List<(Guid SessionId, LapCompletedRequest Request)> RecordedLaps { get; } = [];

    public List<TelemetryBatchRequest<FakeSample>> UploadedBatches { get; } = [];

    /// <summary>Every attempt, also the failed ones.</summary>
    public List<TimingBatchRequest> UploadedTiming { get; } = [];

    public Exception? FailTimingWith { get; init; }

    /// <summary>How many attempts <see cref="FailTimingWith"/> is for.</summary>
    public int FailTimingTimes { get; init; } = int.MaxValue;

    /// <summary>Simulates a failure returned by the HTTP resilience pipeline.</summary>
    public Exception? FailUploadsWith { get; set; }

    /// <summary>Batches that were attempted while <see cref="FailUploadsWith"/> was set, in order.</summary>
    public List<TelemetryBatchRequest<FakeSample>> FailedUploadAttempts { get; } = [];

    public Task CreateSessionAsync(SessionCreateRequest request, CancellationToken cancellationToken = default)
    {
        lock (_log)
        {
            _log.Add($"CreateSession:{request.SessionId}");
        }

        CreatedSessions.Add(request);
        return OnCreate?.Invoke(request, cancellationToken) ?? Task.CompletedTask;
    }

    public Task UpdateSessionAsync(Guid sessionId, SessionUpdateRequest request, CancellationToken cancellationToken = default)
    {
        lock (_log)
        {
            _log.Add($"UpdateSession:{sessionId}");
        }

        UpdatedSessions.Add((sessionId, request));
        return OnUpdate?.Invoke(cancellationToken) ?? Task.CompletedTask;
    }

    public Task RecordLapAsync(Guid sessionId, LapCompletedRequest request, CancellationToken cancellationToken = default)
    {
        lock (_log)
        {
            _log.Add($"RecordLap:{sessionId}:{request.LapNumber}");
        }

        RecordedLaps.Add((sessionId, request));
        return OnLap?.Invoke(cancellationToken) ?? Task.CompletedTask;
    }

    public Task UploadTimingBatchAsync(Guid sessionId, TimingBatchRequest batch, CancellationToken cancellationToken = default)
    {
        lock (_log)
        {
            _log.Add($"UploadTiming:{sessionId}:{batch.Snapshots.Count}");
        }

        UploadedTiming.Add(batch);
        return FailTimingWith is { } failure && UploadedTiming.Count <= FailTimingTimes ? Task.FromException(failure) : Task.CompletedTask;
    }

    public async Task<TelemetryBatchResponse> UploadTelemetryBatchAsync<TSample>(Guid sessionId, TelemetryBatchRequest<TSample> request, CancellationToken cancellationToken = default)
        where TSample : class, ITelemetrySample
    {
        var batch = request.ShouldBeOfType<TelemetryBatchRequest<FakeSample>>();

        if (FailUploadsWith is { } failure)
        {
            lock (_log)
            {
                _log.Add($"UploadBatchFailed:{sessionId}:{batch.Samples.Count}");
            }

            FailedUploadAttempts.Add(batch);
            throw failure;
        }

        lock (_log)
        {
            _log.Add($"UploadBatch:{sessionId}:{batch.Samples.Count}");
        }

        if (OnUpload is not null)
        {
            await OnUpload(batch, cancellationToken);
        }

        UploadedBatches.Add(batch);
        return new TelemetryBatchResponse(batch.Samples.Count, 0, 0);
    }
}
