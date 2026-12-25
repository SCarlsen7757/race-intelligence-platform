using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.Core.Repositories;

/// <param name="SimDriverId">See <see cref="Driver.SimDriverId"/>.</param>
/// <param name="Name">What the driver was called.</param>
/// <param name="At">When.</param>
public sealed record SeenDriver(string SimDriverId, string Name, DateTimeOffset At);

/// <summary>Knows drivers by the simulator's id, and notes the names that they have had.</summary>
/// <remarks>
/// Uploads run at the same time and meet the same drivers. So that they wait for each other instead of getting stuck,
/// each writes them in the same order, and before the cars of a session.
/// </remarks>
public sealed class DriverRepository(TelemetryDbContext db)
{
    /// <summary>Adds those that are new, and returns our ids by those of the simulator.</summary>
    /// <remarks>Call it in a transaction, and once. A second call could break the order.</remarks>
    public async Task<IReadOnlyDictionary<string, Guid>> PutAsync(IReadOnlyCollection<SeenDriver> seen, CancellationToken ct = default)
    {
        if (seen.Count == 0)
        {
            return new Dictionary<string, Guid>();
        }

        var simIds = seen.Select(driver => driver.SimDriverId).Distinct().Order(StringComparer.Ordinal).ToArray();
        var known = await FindAsync(simIds, ct).ConfigureAwait(false);
        if (known.Count < simIds.Length)
        {
            var added = simIds.Where(id => !known.ContainsKey(id)).ToArray();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO drivers (id, sim_driver_id, created_at)
                SELECT id, sim_driver_id, {DateTimeOffset.UtcNow}
                FROM unnest({added.Select(_ => Guid.CreateVersion7()).ToArray()}, {added}) WITH ORDINALITY AS added (id, sim_driver_id, place)
                ORDER BY place
                ON CONFLICT (sim_driver_id) DO NOTHING
                """, ct).ConfigureAwait(false);
            // Somebody else can have added some of them just now.
            known = await FindAsync(simIds, ct).ConfigureAwait(false);
        }

        await NoteNamesAsync([.. seen.Select(driver => (known[driver.SimDriverId], driver.Name, driver.At))], ct).ConfigureAwait(false);
        return known;
    }

    /// <summary>
    /// Who drove a recording for which the simulator gave no id, which it does not offline. That is whoever has had this
    /// name in the recordings of the same uploader, as other people can have it too.
    /// </summary>
    /// <returns>Null when it is nobody, or when it could be several.</returns>
    public async Task<Guid?> FindByNameAsync(Guid uploaderId, string? name, DateTimeOffset at, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var found = await DriversNamed(uploaderId, name.Trim()).Distinct().Take(2).ToListAsync(ct).ConfigureAwait(false);
        if (found is not [var driverId])
        {
            return null;
        }

        await NoteNamesAsync([(driverId, name, at)], ct).ConfigureAwait(false);
        return driverId;
    }

    /// <summary>
    /// The other way around: the recordings from before the id was known are this driver's too. Not when this uploader has
    /// recorded somebody else with the name.
    /// </summary>
    public async Task ClaimAsync(Guid driverId, Guid uploaderId, string? name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var unknown = OwnEntries(uploaderId).Where(entry => entry.DriverId == null && entry.DisplayName == name);
        if (await unknown.AnyAsync(ct).ConfigureAwait(false)
            && await DriversNamed(uploaderId, name.Trim()).AllAsync(other => other == driverId, ct).ConfigureAwait(false))
        {
            await unknown.ExecuteUpdateAsync(set => set.SetProperty(entry => entry.DriverId, driverId), ct).ConfigureAwait(false);
        }
    }

    /// <summary>The newest name of each.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> NamesOfAsync(IReadOnlyCollection<Guid> driverIds, CancellationToken ct = default) =>
        (await db.DriverNames.AsNoTracking().Where(name => driverIds.Contains(name.DriverId)).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(name => name.DriverId)
            .ToDictionary(
                names => names.Key,
                names => names.OrderByDescending(name => name.LastSeenAt).ThenByDescending(name => name.FirstSeenAt).ThenBy(name => name.Name, StringComparer.Ordinal).First().Name);

    /// <summary>Whom this uploader has recorded, of those who have ever had the name.</summary>
    private IQueryable<Guid> DriversNamed(Guid uploaderId, string name) => OwnEntries(uploaderId)
        .Where(entry => db.DriverNames.Any(other => other.DriverId == entry.DriverId && other.Name == name))
        .Select(entry => entry.DriverId!.Value);

    /// <summary>The cars that this uploader's telemetry comes from.</summary>
    private IQueryable<RaceIntelligence.Core.Storage.SessionEntry> OwnEntries(Guid uploaderId) =>
        db.SessionEntries.Where(entry => db.Recordings.Any(recording => recording.UploaderId == uploaderId
            && recording.SessionId == EF.Property<Guid>(entry, TimingRepository.SessionId) && recording.EntryNumber == entry.EntryNumber));

    private Task<Dictionary<string, Guid>> FindAsync(string[] simIds, CancellationToken ct) => db.Drivers.AsNoTracking()
        .Where(driver => simIds.Contains(driver.SimDriverId))
        .ToDictionaryAsync(driver => driver.SimDriverId, driver => driver.Id, ct);

    private async Task NoteNamesAsync(IReadOnlyCollection<(Guid DriverId, string Name, DateTimeOffset At)> seen, CancellationToken ct)
    {
        // A computer whose clock is far ahead would otherwise have the newest name for good.
        var now = DateTimeOffset.UtcNow;
        var names = seen
            .Where(one => !string.IsNullOrWhiteSpace(one.Name))
            .GroupBy(one => (one.DriverId, Name: one.Name.Trim()), one => one.At < now ? one.At : now)
            .OrderBy(name => name.Key.DriverId).ThenBy(name => name.Key.Name, StringComparer.Ordinal)
            .ToList();
        if (names.Count == 0)
        {
            return;
        }

        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO driver_names (driver_id, name, first_seen_at, last_seen_at)
            SELECT driver_id, name, first_seen_at, last_seen_at
            FROM unnest(
                {names.Select(name => name.Key.DriverId).ToArray()}, {names.Select(name => name.Key.Name).ToArray()},
                {names.Select(name => name.Min().ToUniversalTime()).ToArray()}, {names.Select(name => name.Max().ToUniversalTime()).ToArray()})
                WITH ORDINALITY AS seen (driver_id, name, first_seen_at, last_seen_at, place)
            ORDER BY place
            ON CONFLICT (driver_id, name) DO UPDATE SET
                first_seen_at = least(driver_names.first_seen_at, excluded.first_seen_at),
                last_seen_at = greatest(driver_names.last_seen_at, excluded.last_seen_at)
            WHERE excluded.first_seen_at < driver_names.first_seen_at OR excluded.last_seen_at > driver_names.last_seen_at
            """, ct).ConfigureAwait(false);
    }
}
