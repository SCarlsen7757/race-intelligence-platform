using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads stored sessions and their laps without tracking entities.</summary>
public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    /// <summary>Continue in descending start time and id order, including ties across pages.</summary>
    public async Task<IReadOnlyList<SessionListRow>> ListAsync(
        int limit,
        SessionCursor? before,
        CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking();

        if (before is { } cursor)
        {
            query = cursor.SessionId is { } id
                ? query.Where(s => s.StartedAt < cursor.StartedAt ||
                    (s.StartedAt == cursor.StartedAt && s.Id.CompareTo(id) < 0))
                : query.Where(s => s.StartedAt < cursor.StartedAt);
        }

        return await query
            .OrderByDescending(s => s.StartedAt)
            .ThenByDescending(s => s.Id)
            .Take(limit)
            .Select(s => new SessionListRow(
                s,
                s.Driver == null ? null : s.Driver.DisplayName,
                s.TrackLayout == null ? null : s.TrackLayout.Track!.Name,
                s.TrackLayout == null ? null : s.TrackLayout.Name,
                s.Car == null ? null : s.Car.Name,
                s.Laps.Count,
                db.TelemetrySamples.Count(t => t.SessionId == s.Id)))
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>One session with its names resolved, or <see langword="null"/> if no such session exists.</summary>
    public async Task<SessionListRow?> FindAsync(Guid id, CancellationToken ct = default) =>
        await db.Sessions
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new SessionListRow(
                s,
                s.Driver == null ? null : s.Driver.DisplayName,
                s.TrackLayout == null ? null : s.TrackLayout.Track!.Name,
                s.TrackLayout == null ? null : s.TrackLayout.Name,
                s.Car == null ? null : s.Car.Name,
                s.Laps.Count,
                db.TelemetrySamples.Count(t => t.SessionId == s.Id)))
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

    /// <summary>Whether a session exists. Cheaper than <see cref="FindAsync"/> when only the answer matters.</summary>
    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default) =>
        await db.Sessions
            .AsNoTracking()
            .AnyAsync(s => s.Id == id, ct)
            .ConfigureAwait(false);

    /// <summary>Every lap of one session, in lap order.</summary>
    /// <remarks>
    /// Unpaged. A lap count is bounded by how long a human sits in a car — hundreds at the extreme
    /// of an endurance stint — and the row is a handful of numbers. Paging it would be machinery for
    /// a size it does not reach.
    /// </remarks>
    public async Task<IReadOnlyList<Lap>> ListLapsAsync(Guid sessionId, CancellationToken ct = default) =>
        await db.Laps
            .AsNoTracking()
            .Where(l => l.SessionId == sessionId)
            .OrderBy(l => l.LapNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
}
