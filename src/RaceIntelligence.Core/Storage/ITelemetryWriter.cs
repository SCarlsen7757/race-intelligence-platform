using RaceIntelligence.Core.Telemetry;

namespace RaceIntelligence.Core.Storage;

/// <summary>Stores one simulator's telemetry samples.</summary>
/// <remarks>
/// <b>Implementations must be idempotent.</b> A collector retries an upload it got no answer to, so
/// a batch that overlaps a stored one must skip the samples that exist and report how many it
/// skipped. Samples are insert-only: nothing implementing this may update or delete one.
/// </remarks>
public interface ITelemetryWriter<in TSample>
    where TSample : class, ITelemetrySample
{
    /// <param name="recordingId">The recording that every sample must belong to.</param>
    /// <param name="samples">The batch, in any order.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ArgumentException">A sample belongs to another recording or holds a value that cannot be stored.</exception>
    Task<TelemetryWriteResult> WriteAsync(Guid recordingId, IReadOnlyList<TSample> samples, CancellationToken ct);
}

/// <param name="Inserted">Samples stored by this call.</param>
/// <param name="Duplicates">Samples skipped because they were already stored.</param>
public sealed record TelemetryWriteResult(int Inserted, int Duplicates);
