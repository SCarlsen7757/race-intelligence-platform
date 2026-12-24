using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

public interface IRecordingReader
{
    Task<StoredRecording?> FindAsync(Guid id, CancellationToken ct);

    Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>Every lap of its driver, in lap order.</summary>
    Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct);
}
