using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Persistence.Core.Repositories;

public sealed class TimingRepository(TelemetryDbContext db) : ITimingWriter, ITimingReader
{
    /// <summary>The property that ties all timing to its session. The types themselves do not have it.</summary>
    public const string SessionId = nameof(SessionId);

    /// <inheritdoc />
    /// <remarks>Everything is stored, or nothing is.</remarks>
    public async Task<int> WriteAsync(
        Guid recordingId,
        IReadOnlyList<TimingEntry> entries,
        IReadOnlyList<TimingSnapshot> snapshots,
        CancellationToken ct = default)
    {
        var sessionId = await db.Recordings
            .Where(recording => recording.Id == recordingId)
            .Select(recording => recording.SessionId)
            .SingleAsync(ct)
            .ConfigureAwait(false);
        var numbers = snapshots.Select(snapshot => snapshot.SnapshotNumber).ToList();
        var storedEntries = await Of<TimingEntry>(sessionId)
            .Select(entry => entry.EntryNumber)
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);
        var storedSnapshots = await Of<TimingSnapshot>(sessionId)
            .Where(snapshot => numbers.Contains(snapshot.SnapshotNumber))
            .Select(snapshot => snapshot.SnapshotNumber)
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);

        foreach (var entry in entries.Where(entry => storedEntries.Add(entry.EntryNumber)))
        {
            db.Entry(entry).Property(SessionId).CurrentValue = sessionId;
            db.Add(entry);
        }

        var stored = 0;
        foreach (var snapshot in snapshots.Where(snapshot => storedSnapshots.Add(snapshot.SnapshotNumber)))
        {
            db.Entry(snapshot).Property(SessionId).CurrentValue = sessionId;
            db.Add(snapshot);
            stored++;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return stored;
    }

    public async Task<IReadOnlyList<TimingEntry>> ListEntriesAsync(Guid sessionId, CancellationToken ct = default) =>
        await Of<TimingEntry>(sessionId)
            .OrderBy(entry => entry.EntryNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

    public async Task<IReadOnlyList<TimingSnapshot>> ReadAsync(
        Guid sessionId, int from, int limit, CancellationToken ct = default) =>
        await Of<TimingSnapshot>(sessionId)
            .Where(snapshot => snapshot.SnapshotNumber >= from)
            .OrderBy(snapshot => snapshot.SnapshotNumber)
            .Take(limit)
            .Include(snapshot => snapshot.Cars.OrderBy(car => car.EntryNumber))
            .ToListAsync(ct)
            .ConfigureAwait(false);

    public IAsyncEnumerable<TimingMoment> ReadMomentsAsync(Guid sessionId) =>
        Of<TimingSnapshot>(sessionId)
            .SelectMany(snapshot => snapshot.Cars, (snapshot, car) => new { snapshot, car })
            .OrderBy(row => row.snapshot.SnapshotNumber)
            .ThenBy(row => row.car.EntryNumber)
            .Select(row => new TimingMoment(
                row.snapshot.SnapshotNumber,
                row.snapshot.CapturedAtUtc,
                row.snapshot.SimulationTime,
                new TimingCar
                {
                    EntryNumber = row.car.EntryNumber,
                    Position = row.car.Position,
                    PositionInClass = row.car.PositionInClass,
                    CompletedLaps = row.car.CompletedLaps,
                    TrackPositionFraction = row.car.TrackPositionFraction,
                    CurrentLapTimeMs = row.car.CurrentLapTimeMs,
                    PreviousLapTimeMs = row.car.PreviousLapTimeMs,
                    CurrentLapValid = row.car.CurrentLapValid,
                    PreviousSectorTimesMs = row.car.PreviousSectorTimesMs,
                    InPitLane = row.car.InPitLane,
                    PitLaneState = row.car.PitLaneState,
                    FinishStatus = row.car.FinishStatus,
                }))
            .AsAsyncEnumerable();

    private IQueryable<T> Of<T>(Guid sessionId)
        where T : class =>
        db.Set<T>().AsNoTracking().Where(row => EF.Property<Guid>(row, SessionId) == sessionId);
}
