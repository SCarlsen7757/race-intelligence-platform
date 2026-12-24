using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Core.Storage;

/// <summary>A timestamp alone is an exclusive filter. A page cursor also breaks ties by id.</summary>
public readonly record struct SessionCursor(DateTimeOffset StartedAt, Guid? RecordingId);

public interface ISessionReader
{
    /// <summary>Newest first. Sessions that started together are ordered by descending id.</summary>
    /// <param name="layoutId">Only sessions on this layout, whose laps can be compared.</param>
    Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, Guid? layoutId, CancellationToken ct);

    Task<StoredSession?> FindAsync(Guid id, CancellationToken ct);

    Task<bool> ExistsAsync(Guid id, CancellationToken ct);

    /// <summary>Every lap of one session, in lap order.</summary>
    Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct);
}
