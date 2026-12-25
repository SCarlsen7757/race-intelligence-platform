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

    /// <summary>Without the driver's name and simulator id, which are not stored with the recording.</summary>
    internal static Expression<Func<Recording, SessionEntry, StoredRecording>> ToStored(RaceRoomDbContext db) => (r, entry) => new StoredRecording
    {
        RecordingId = r.Id,
        SessionId = r.SessionId,
        EntryNumber = r.EntryNumber,
        ClockAhead = r.ClockAhead,
        StartedAtUtc = r.StartedAt,
        EndedAtUtc = r.EndedAt,
        DriverId = entry.DriverId,
        SimDriverId = string.Empty,
        DriverName = string.Empty,
        CarName = r.Car == null ? null : r.Car.Name,
        Details = r.Details,
        DriverMismatch = r.DriverMismatch,
        LapCount = r.Laps.Count,
        BestLapTime = r.Laps.Where(l => l.IsValid == true).Min(l => l.LapTime),
        HasTelemetry = db.TelemetrySamples.Any(t => t.RecordingId == r.Id),
    };
}
