using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.RaceRoom.Configurations;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads stored sessions and their laps without tracking entities.</summary>
public sealed class SessionReadRepository(RaceRoomDbContext db) : ISessionReader
{
    /// <summary>Continue in descending start time and id order, including ties across pages.</summary>
    public async Task<IReadOnlyList<StoredSession>> ListAsync(
        int limit,
        SessionCursor? before,
        Guid? layoutId,
        CancellationToken ct)
    {
        var query = db.Sessions.AsNoTracking();

        if (layoutId is { } layout)
        {
            query = query.Where(s => s.TrackLayoutId == layout);
        }

        if (before is { } cursor)
        {
            query = cursor.RecordingId is { } id
                ? query.Where(s => s.StartedAt < cursor.StartedAt ||
                    (s.StartedAt == cursor.StartedAt && s.Id.CompareTo(id) < 0))
                : query.Where(s => s.StartedAt < cursor.StartedAt);
        }

        return await query
            .OrderByDescending(s => s.StartedAt)
            .ThenByDescending(s => s.Id)
            .Take(limit)
            .Select(Projection())
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>One session with its names resolved, or <see langword="null"/> if no such session exists.</summary>
    public async Task<StoredSession?> FindAsync(Guid id, CancellationToken ct = default) =>
        await db.Sessions
            .AsNoTracking()
            .Where(s => s.Id == id)
            .Select(Projection())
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
    public async Task<IReadOnlyList<LapInfo>> ListLapsAsync(Guid recordingId, CancellationToken ct = default)
    {
        var rows = await db.Laps
            .AsNoTracking()
            .Where(l => l.RecordingId == recordingId)
            .OrderBy(l => l.LapNumber)
            .Select(l => new { Lap = l, FuelUsed = EF.Property<float?>(l, LapConfiguration.FuelUsed) })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return
        [
            .. rows.Select(row => new LapInfo
            {
                RecordingId = row.Lap.RecordingId,
                LapNumber = row.Lap.LapNumber,
                LapTime = row.Lap.LapTime,
                QualityScore = row.Lap.QualityScore,
                IsValid = row.Lap.IsValid,
                Details = row.FuelUsed is null ? null : RaceRoomDetails.ToJson(new RaceRoomLapDetails(row.FuelUsed)),
            }),
        ];
    }

    private Expression<Func<Session, StoredSession>> Projection() => s => new StoredSession
    {
        RecordingId = s.Id,
        StartedAtUtc = s.StartedAt,
        EndedAtUtc = s.EndedAt,
        DriverName = s.Driver == null ? null : s.Driver.DisplayName,
        PlayerName = s.PlayerName,
        TrackName = s.TrackLayout == null ? null : s.TrackLayout.Track!.Name,
        LayoutName = s.TrackLayout == null ? null : s.TrackLayout.Name,
        LayoutId = s.TrackLayoutId,
        // RaceRoom reports a length it does not know as zero or less.
        LayoutLengthMeters = s.TrackLayout == null || s.TrackLayout.LengthMeters <= 0
            ? null
            : s.TrackLayout.LengthMeters,
        CarName = s.Car == null ? null : s.Car.Name,
        SessionType = s.SessionType,
        Details = s.Details,
        DriverMismatch = s.DriverMismatch,
        LapCount = s.Laps.Count,
        BestLapTime = s.Laps.Where(l => l.IsValid).Min(l => l.LapTime),
        SampleCount = db.TelemetrySamples.Count(t => t.RecordingId == s.Id),
    };
}
