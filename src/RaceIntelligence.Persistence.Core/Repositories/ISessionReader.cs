using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.Core.Repositories;

/// <summary>A timestamp alone is an exclusive filter. A page cursor also breaks ties by id.</summary>
public readonly record struct SessionCursor(DateTimeOffset StartedAt, Guid? SessionId);

public interface ISessionReader
{
    Task<IReadOnlyList<SessionListRow>> ListAsync(int limit, SessionCursor? before, CancellationToken ct);
    Task<SessionListRow?> FindAsync(Guid id, CancellationToken ct);
    Task<bool> ExistsAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<Lap>> ListLapsAsync(Guid sessionId, CancellationToken ct);
}

/// <summary>
/// A session together with the names and counts that only a join can supply.
/// </summary>
/// <remarks>
/// Exists because the four names live on four other tables and the two counts are aggregates, so
/// none of them fit on <see cref="Session"/> — and materialising the navigations instead
/// would pull whole rows to read one string from each.
/// </remarks>
/// <param name="Session">The session row itself.</param>
/// <param name="DriverName">The driver's current display name, if the session has a driver.</param>
/// <param name="TrackName">The track's name, if the layout resolved.</param>
/// <param name="LayoutName">The layout's name, if the layout resolved.</param>
/// <param name="CarName">The car's name, if the car resolved.</param>
/// <param name="LapCount">How many laps this session recorded.</param>
/// <param name="SampleCount">How many telemetry samples this session recorded.</param>
public sealed record SessionListRow(
    Session Session,
    string? DriverName,
    string? TrackName,
    string? LayoutName,
    string? CarName,
    int LapCount,
    int SampleCount);
