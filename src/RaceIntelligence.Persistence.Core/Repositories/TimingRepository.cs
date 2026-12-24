using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.Core.Repositories;

public sealed class TimingRepository(TelemetryDbContext db) : ITimingWriter, ITimingReader
{
    /// <summary>The property that ties all timing to its session. The types themselves do not have it.</summary>
    public const string SessionId = nameof(SessionId);

    /// <inheritdoc />
    /// <remarks>Everything is stored, or nothing is.</remarks>
    public async Task<int> WriteAsync(Guid recordingId, TimingBatch batch, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var sessionId = await SessionLock.TakeForRecordingAsync(db, recordingId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"There is no recording {recordingId}.");
        var numbers = batch.Snapshots.Select(snapshot => snapshot.SnapshotNumber).ToList();
        var storedSnapshots = await Of<TimingSnapshot>(sessionId)
            .Where(snapshot => numbers.Contains(snapshot.SnapshotNumber))
            .Select(snapshot => snapshot.SnapshotNumber)
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);
        var added = batch.Snapshots.Where(snapshot => storedSnapshots.Add(snapshot.SnapshotNumber)).ToList();
        if (added.Count == 0)
        {
            // Sent before, and so was all that came with it. By now the entries can be newer than these.
            return 0;
        }

        foreach (var snapshot in added)
        {
            Add(sessionId, snapshot);
        }

        await PutEntriesAsync(sessionId, batch.Entries, ct).ConfigureAwait(false);
        await PutLapsAsync(sessionId, batch.Laps, ct).ConfigureAwait(false);
        await PutPitVisitsAsync(sessionId, batch.PitVisits, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return added.Count;
    }

    private async Task PutEntriesAsync(Guid sessionId, IReadOnlyList<SessionEntry> entries, CancellationToken ct)
    {
        var stored = await Of<SessionEntry>(sessionId).AsTracking()
            .ToDictionaryAsync(entry => entry.EntryNumber, ct).ConfigureAwait(false);
        foreach (var entry in entries)
        {
            Put(sessionId, stored, entry.EntryNumber, entry);
        }
    }

    private async Task PutPitVisitsAsync(Guid sessionId, IReadOnlyList<PitVisit> visits, CancellationToken ct)
    {
        if (visits.Count == 0)
        {
            return;
        }

        var numbers = visits.Select(visit => visit.EntryNumber).ToList();
        var stored = await Of<PitVisit>(sessionId).AsTracking()
            .Where(visit => numbers.Contains(visit.EntryNumber))
            .ToDictionaryAsync(visit => (visit.EntryNumber, visit.VisitNumber), ct).ConfigureAwait(false);
        foreach (var visit in visits)
        {
            // A driver who starts again counts from zero again.
            Put(sessionId, stored, (visit.EntryNumber, visit.VisitNumber), visit);
        }
    }

    private async Task PutLapsAsync(Guid sessionId, IReadOnlyList<TimedLap> laps, CancellationToken ct)
    {
        if (laps.Count == 0)
        {
            return;
        }

        var entries = laps.Select(lap => lap.EntryNumber).ToList();
        var numbers = laps.Select(lap => lap.LapNumber).ToList();
        var stored = await db.Laps
            .Where(lap => lap.SessionId == sessionId && entries.Contains(lap.EntryNumber) && numbers.Contains(lap.LapNumber))
            .ToDictionaryAsync(lap => (lap.EntryNumber, lap.LapNumber), ct)
            .ConfigureAwait(false);
        foreach (var lap in laps)
        {
            var key = (lap.EntryNumber, lap.LapNumber);
            if (!stored.TryGetValue(key, out var row))
            {
                stored[key] = row = new Lap { SessionId = sessionId, EntryNumber = lap.EntryNumber, LapNumber = lap.LapNumber };
                db.Laps.Add(row);
            }

            var time = lap.LapTimeMs is { } milliseconds ? TimeSpan.FromMilliseconds(milliseconds) : (TimeSpan?)null;
            row.Position = lap.Position;
            row.CrossedAt = lap.CrossedAtUtc;
            row.SectorTimesMs = lap.SectorTimesMs;

            // The driver's own collector knows better.
            row.LapTime = row.RecordingId is null ? time : row.LapTime ?? time;
            row.IsValid = row.RecordingId is null ? lap.IsValid : row.IsValid;
        }
    }

    private void Put<TKey, T>(Guid sessionId, Dictionary<TKey, T> stored, TKey key, T value)
        where TKey : notnull
        where T : class
    {
        if (stored.TryGetValue(key, out var row))
        {
            db.Entry(row).CurrentValues.SetValues(value);
        }
        else
        {
            Add(sessionId, value);
            stored[key] = value;
        }
    }

    private void Add<T>(Guid sessionId, T value)
        where T : class
    {
        db.Entry(value).Property(SessionId).CurrentValue = sessionId;
        db.Add(value);
    }

    public async Task<IReadOnlyList<TimedCar>> ListCarsAsync(Guid sessionId, CancellationToken ct = default)
    {
        var entries = await Of<SessionEntry>(sessionId)
            .Where(entry => entry.LastSeenAtUtc != null)
            .OrderBy(entry => entry.EntryNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var recorded = await db.Recordings
            .Where(recording => recording.SessionId == sessionId)
            .Select(recording => recording.EntryNumber)
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);
        var laps = await db.Laps.AsNoTracking()
            .Where(lap => lap.SessionId == sessionId)
            .OrderBy(lap => lap.LapNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var visits = await Of<PitVisit>(sessionId)
            .OrderBy(visit => visit.VisitNumber)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var lapsOf = laps.ToLookup(lap => lap.EntryNumber);
        var visitsOf = visits.ToLookup(visit => visit.EntryNumber);
        return
        [
            .. entries.Select(entry => new TimedCar(
                entry,
                recorded.Contains(entry.EntryNumber),
                [.. lapsOf[entry.EntryNumber].Where(lap => lap.LapNumber <= entry.CompletedLaps).Select(ToTimedLap)],
                [.. visitsOf[entry.EntryNumber].Where(visit => visit.VisitNumber < entry.PitVisitCount)])),
        ];
    }

    private static TimedLap ToTimedLap(Lap lap) => new()
    {
        EntryNumber = lap.EntryNumber,
        LapNumber = lap.LapNumber,
        CrossedAtUtc = lap.CrossedAt,
        Position = lap.Position,
        LapTimeMs = (float?)lap.LapTime?.TotalMilliseconds,
        SectorTimesMs = lap.SectorTimesMs,
        IsValid = lap.IsValid,
    };

    public async Task<IReadOnlyList<TimingSnapshot>> ReadAsync(
        Guid sessionId, int from, int limit, CancellationToken ct = default) =>
        await Of<TimingSnapshot>(sessionId)
            .Where(snapshot => snapshot.SnapshotNumber >= from)
            .OrderBy(snapshot => snapshot.SnapshotNumber)
            .Take(limit)
            .Include(snapshot => snapshot.Cars.OrderBy(car => car.EntryNumber))
            .ToListAsync(ct)
            .ConfigureAwait(false);

    private IQueryable<T> Of<T>(Guid sessionId)
        where T : class =>
        db.Set<T>().AsNoTracking().Where(row => EF.Property<Guid>(row, SessionId) == sessionId);
}
