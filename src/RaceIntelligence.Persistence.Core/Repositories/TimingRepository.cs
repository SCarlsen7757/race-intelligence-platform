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
        Guid sessionId,
        IReadOnlyList<TimingEntry> entries,
        IReadOnlyList<TimingSnapshot> snapshots,
        CancellationToken ct = default)
    {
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

    private IQueryable<T> Of<T>(Guid sessionId)
        where T : class =>
        db.Set<T>().AsNoTracking().Where(row => EF.Property<Guid>(row, SessionId) == sessionId);
}
