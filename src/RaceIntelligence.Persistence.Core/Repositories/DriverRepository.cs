using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.Core.Entities;

namespace RaceIntelligence.Persistence.Core.Repositories;

/// <param name="SimDriverId">See <see cref="Driver.SimDriverId"/>.</param>
/// <param name="Name">What the driver was called.</param>
/// <param name="At">When.</param>
/// <param name="IsComputer">See <see cref="Driver.IsComputer"/>.</param>
public sealed record SeenDriver(string SimDriverId, string Name, DateTimeOffset At, bool IsComputer = false);

/// <param name="Name">The newest. Null if the simulator never gave one.</param>
/// <param name="IsComputer">See <see cref="Driver.IsComputer"/>.</param>
public sealed record KnownDriver(string? Name, bool IsComputer);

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
            var computers = seen.Where(driver => driver.IsComputer).Select(driver => driver.SimDriverId).ToHashSet();
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO drivers (id, sim_driver_id, is_computer, created_at)
                SELECT id, sim_driver_id, is_computer, {DateTimeOffset.UtcNow}
                FROM unnest({added.Select(_ => Guid.CreateVersion7()).ToArray()}, {added}, {added.Select(computers.Contains).ToArray()})
                    WITH ORDINALITY AS added (id, sim_driver_id, is_computer, place)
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
    /// Who drove the recordings of these sessions for which the simulator gave no id, which it does not offline. That is the
    /// only driver whom the same uploader has recorded with this name, as other people can have it too.
    /// </summary>
    /// <remarks>
    /// It is a guess, so it is only made when reading. Stored, it would depend on what had been uploaded by then, and look
    /// like something that the simulator said.
    /// </remarks>
    /// <returns>By session and car.</returns>
    public async Task<IReadOnlyDictionary<(Guid SessionId, int EntryNumber), Guid>> FindOfflineAsync(
        IReadOnlyCollection<Guid> sessionIds, CancellationToken ct = default)
    {
        if (sessionIds.Count == 0)
        {
            return new Dictionary<(Guid, int), Guid>();
        }

        var recorded = db.Recordings.AsNoTracking().Join(
            db.SessionEntries,
            recording => new { recording.SessionId, recording.EntryNumber },
            entry => new { SessionId = EF.Property<Guid>(entry, TimingRepository.SessionId), entry.EntryNumber },
            (recording, entry) => new { recording.UploaderId, recording.SessionId, recording.EntryNumber, entry.DriverId, Name = entry.DisplayName.Trim() });
        var found = await recorded
            .Where(offline => sessionIds.Contains(offline.SessionId) && offline.DriverId == null && offline.Name != "")
            .Join(
                recorded.Where(known => known.DriverId != null),
                offline => new { offline.UploaderId, offline.Name },
                known => new { known.UploaderId, known.Name },
                (offline, known) => new { offline.SessionId, offline.EntryNumber, DriverId = known.DriverId!.Value })
            .Distinct()
            .ToListAsync(ct).ConfigureAwait(false);
        return found
            .GroupBy(match => (match.SessionId, match.EntryNumber), match => match.DriverId)
            .Where(drivers => drivers.Count() == 1)
            .ToDictionary(drivers => drivers.Key, drivers => drivers.Single());
    }

    /// <summary>What is known of each.</summary>
    public async Task<IReadOnlyDictionary<Guid, KnownDriver>> DescribeAsync(IReadOnlyCollection<Guid> driverIds, CancellationToken ct = default) => driverIds.Count == 0
        ? new Dictionary<Guid, KnownDriver>()
        : (await db.Drivers.AsNoTracking()
            .Where(driver => driverIds.Contains(driver.Id))
            .Select(driver => new { driver.Id, driver.IsComputer, Names = db.DriverNames.Where(name => name.DriverId == driver.Id).ToList() })
            .ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(
                driver => driver.Id,
                driver => new KnownDriver(
                    driver.Names.OrderByDescending(name => name.LastSeenAt).ThenByDescending(name => name.FirstSeenAt).ThenBy(name => name.Name, StringComparer.Ordinal).FirstOrDefault()?.Name,
                    driver.IsComputer));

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
