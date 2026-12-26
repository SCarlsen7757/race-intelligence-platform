namespace RaceIntelligence.Core.Storage;

/// <summary>A timestamp alone is an exclusive filter. A page cursor also breaks ties by id.</summary>
public readonly record struct SessionCursor(DateTimeOffset StartedAt, Guid? SessionId);

/// <summary>Reads what everybody in a session has in common, and who recorded it.</summary>
/// <remarks>
/// An id finds the session that has it, and also the one with a recording that has it. So the id of a session that
/// has become one with somebody else's still works.
/// </remarks>
public interface ISessionReader
{
    /// <summary>Newest first. Those that started together are ordered by descending id.</summary>
    /// <param name="layoutId">Only those on this layout, by the simulator's own id. Their laps can be compared.</param>
    Task<IReadOnlyList<StoredSession>> ListAsync(int limit, SessionCursor? before, string? layoutId, CancellationToken ct);

    Task<StoredSession?> FindAsync(Guid id, CancellationToken ct);

    /// <summary>The id of the session alone, or null when there is none.</summary>
    Task<Guid?> FindIdAsync(Guid id, CancellationToken ct);
}
