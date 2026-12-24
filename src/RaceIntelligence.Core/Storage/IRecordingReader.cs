using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

/// <summary>A timestamp alone is an exclusive filter. A page cursor also breaks ties by id.</summary>
public readonly record struct RecordingCursor(DateTimeOffset StartedAt, Guid? RecordingId);

public interface IRecordingReader
{
    /// <summary>Newest first. Those that started together are ordered by descending id.</summary>
    /// <param name="layoutId">Only those on this layout, whose laps can be compared.</param>
    Task<IReadOnlyList<StoredRecording>> ListAsync(int limit, RecordingCursor? before, Guid? layoutId, CancellationToken ct);

    Task<StoredRecording?> FindAsync(Guid id, CancellationToken ct);

    Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>Every lap of its driver, in lap order.</summary>
    Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct);
}
