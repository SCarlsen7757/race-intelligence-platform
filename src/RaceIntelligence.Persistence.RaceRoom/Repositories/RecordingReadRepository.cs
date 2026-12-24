using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;
using RaceIntelligence.Persistence.RaceRoom.Configurations;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads recordings and their laps without tracking entities.</summary>
public sealed class RecordingReadRepository(RaceRoomDbContext db) : IRecordingReader
{
    /// <summary>Continue in descending start time and id order, including ties across pages.</summary>
    public async Task<IReadOnlyList<StoredRecording>> ListAsync(
        int limit,
        RecordingCursor? before,
        Guid? layoutId,
        CancellationToken ct)
    {
        var query = db.Recordings.AsNoTracking();

        if (layoutId is { } layout)
        {
            query = query.Where(r => r.Session!.TrackLayoutId == layout);
        }

        if (before is { } cursor)
        {
            query = cursor.RecordingId is { } id
                ? query.Where(r => r.StartedAt < cursor.StartedAt ||
                    (r.StartedAt == cursor.StartedAt && r.Id.CompareTo(id) < 0))
                : query.Where(r => r.StartedAt < cursor.StartedAt);
        }

        return await query
            .OrderByDescending(r => r.StartedAt)
            .ThenByDescending(r => r.Id)
            .Take(limit)
            .Select(Projection())
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    /// <summary>One recording with its names resolved, or <see langword="null"/> if it does not exist.</summary>
    public async Task<StoredRecording?> FindAsync(Guid id, CancellationToken ct = default) =>
        await db.Recordings
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(Projection())
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

    /// <summary>Whether a recording exists. Cheaper than <see cref="FindAsync"/> when only the answer matters.</summary>
    public async Task<bool> ExistsAsync(Guid id, CancellationToken ct = default) =>
        await db.Recordings
            .AsNoTracking()
            .AnyAsync(r => r.Id == id, ct)
            .ConfigureAwait(false);

    /// <summary>Every lap of its driver, in lap order.</summary>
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
                RecordingId = recordingId,
                LapNumber = row.Lap.LapNumber,
                LapTime = row.Lap.LapTime,
                QualityScore = row.Lap.QualityScore,
                IsValid = row.Lap.IsValid == true,
                Details = row.FuelUsed is null ? null : RaceRoomDetails.ToJson(new RaceRoomLapDetails(row.FuelUsed)),
            }),
        ];
    }

    private Expression<Func<Recording, StoredRecording>> Projection() => r => new StoredRecording
    {
        RecordingId = r.Id,
        SessionId = r.SessionId,
        EntryNumber = r.EntryNumber,
        ClockAhead = r.ClockAhead,
        StartedAtUtc = r.StartedAt,
        EndedAtUtc = r.EndedAt,
        DriverName = r.Driver == null ? null : r.Driver.DisplayName,
        PlayerName = r.PlayerName,
        TrackName = r.Session!.TrackLayout == null ? null : r.Session!.TrackLayout.Track!.Name,
        LayoutName = r.Session!.TrackLayout == null ? null : r.Session!.TrackLayout.Name,
        LayoutId = r.Session!.TrackLayoutId,
        // RaceRoom reports a length it does not know as zero or less.
        LayoutLengthMeters = r.Session!.TrackLayout == null || r.Session!.TrackLayout.LengthMeters <= 0
            ? null
            : r.Session!.TrackLayout.LengthMeters,
        CarName = r.Car == null ? null : r.Car.Name,
        SessionType = r.Session!.SessionType,
        Details = r.Details,
        DriverMismatch = r.DriverMismatch,
        LapCount = r.Laps.Count,
        BestLapTime = r.Laps.Where(l => l.IsValid == true).Min(l => l.LapTime),
        SampleCount = db.TelemetrySamples.Count(t => t.RecordingId == r.Id),
    };
}
