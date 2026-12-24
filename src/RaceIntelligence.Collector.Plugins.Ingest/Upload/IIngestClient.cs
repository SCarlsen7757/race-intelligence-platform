using RaceIntelligence.Core.Telemetry;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Collector.Plugins.Ingest.Upload;

/// <summary>
/// Typed client over the ingest API's recording, lap, and telemetry-batch endpoints — the collector's
/// only channel to the outside world. The collector holds no database credentials; every write it
/// makes goes through this interface and, in turn, plain HTTP.
/// </summary>
public interface IIngestClient
{
    /// <summary>
    /// Registers a new recording with the ingest API (<c>POST /api/v1/recordings</c>). Idempotent on
    /// <see cref="RecordingCreateRequest.RecordingId"/> — safe to retry.
    /// </summary>
    Task CreateRecordingAsync(RecordingCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies a partial update to an existing recording (<c>PATCH /api/v1/recordings/{id}</c>), most
    /// notably setting <see cref="RecordingUpdateRequest.EndedAtUtc"/> once the session finishes.
    /// </summary>
    Task UpdateRecordingAsync(Guid recordingId, RecordingUpdateRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records (or upserts) a completed lap's summary statistics (<c>POST /api/v1/recordings/{id}/laps</c>).
    /// </summary>
    Task RecordLapAsync(Guid recordingId, LapCompletedRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uploads a batch of raw telemetry samples (<c>POST /api/v1/recordings/{id}/telemetry:batch</c>),
    /// MessagePack-encoded for the hot path.
    /// </summary>
    Task<TelemetryBatchResponse> UploadTelemetryBatchAsync<TSample>(Guid recordingId, TelemetryBatchRequest<TSample> batch, CancellationToken cancellationToken = default)
        where TSample : class, ITelemetrySample;

    /// <summary>Uploads the timing of every car (<c>POST /api/v1/recordings/{id}/timing:batch</c>), in MessagePack.</summary>
    Task UploadTimingBatchAsync(Guid recordingId, TimingBatchRequest batch, CancellationToken cancellationToken = default);
}
