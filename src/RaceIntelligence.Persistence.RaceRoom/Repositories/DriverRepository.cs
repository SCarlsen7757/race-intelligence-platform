using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <param name="SimDriverId">See <see cref="Driver.SimDriverId"/>.</param>
/// <param name="Name">What the driver was called.</param>
/// <param name="At">When.</param>
/// <param name="IsComputer">See <see cref="Driver.IsComputer"/>.</param>
public sealed record SeenDriver(string SimDriverId, string Name, DateTimeOffset At, bool IsComputer = false);

/// <summary>What a driver we know was called, and when.</summary>
public sealed record SeenName(Guid DriverId, string Name, DateTimeOffset At);

/// <param name="SimDriverId">See <see cref="Driver.SimDriverId"/>.</param>
/// <param name="Name">The newest.</param>
/// <param name="IsComputer">See <see cref="Driver.IsComputer"/>.</param>
public sealed record KnownDriver(string SimDriverId, string Name, bool IsComputer);

/// <summary>Knows drivers by the simulator's id, and notes the names that they have had.</summary>
/// <remarks>
/// Uploads run at the same time and meet the same drivers. So that they wait for each other instead of getting stuck,
/// each writes them in the same order, and before the cars of a session.
/// </remarks>
public sealed class DriverRepository(RaceRoomDbContext db)
{
    /// <summary>What somebody is called whose name the simulator has never given.</summary>
    private const string Unnamed = "Unknown driver";

    /// <summary>Adds those that are new, and returns our ids by those of the simulator.</summary>
    /// <param name="seen">Drivers by the simulator's id.</param>
    /// <param name="names">More names to note, of drivers whom we know already.</param>
    /// <param name="ct">Cancels it.</param>
    /// <remarks>Call it in a transaction, and once. A second call could break the order.</remarks>
    public async Task<IReadOnlyDictionary<string, Guid>> PutAsync(
        IReadOnlyCollection<SeenDriver> seen, IReadOnlyCollection<SeenName> names, CancellationToken ct = default)
    {
        var simIds = seen.Select(driver => driver.SimDriverId).Distinct().Order(StringComparer.Ordinal).ToArray();
        var known = simIds.Length == 0 ? [] : await FindAsync(simIds, ct).ConfigureAwait(false);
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

        await NoteNamesAsync([.. names, .. seen.Select(driver => new SeenName(known[driver.SimDriverId], driver.Name, driver.At))], ct).ConfigureAwait(false);
        return known;
    }

    /// <summary>Which of these the simulator has never given a name of.</summary>
    public Task<HashSet<Guid>> FindNamelessAsync(IReadOnlyCollection<Guid> driverIds, CancellationToken ct = default) => db.Drivers
        .Where(driver => driverIds.Contains(driver.Id) && !db.DriverNames.Any(name => name.DriverId == driver.Id))
        .Select(driver => driver.Id)
        .ToHashSetAsync(ct);

    /// <summary>What is known of each.</summary>
    public async Task<IReadOnlyDictionary<Guid, KnownDriver>> DescribeAsync(IReadOnlyCollection<Guid> driverIds, CancellationToken ct = default) => driverIds.Count == 0
        ? []
        : (await db.Drivers.AsNoTracking()
            .Where(driver => driverIds.Contains(driver.Id))
            .Select(driver => new { driver.Id, driver.SimDriverId, driver.IsComputer, Names = db.DriverNames.Where(name => name.DriverId == driver.Id).ToList() })
            .ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(
                driver => driver.Id,
                driver => new KnownDriver(
                    driver.SimDriverId,
                    driver.Names.OrderByDescending(name => name.LastSeenAt).ThenByDescending(name => name.FirstSeenAt).ThenBy(name => name.Name, StringComparer.Ordinal).FirstOrDefault()?.Name ?? Unnamed,
                    driver.IsComputer));

    private Task<Dictionary<string, Guid>> FindAsync(string[] simIds, CancellationToken ct) => db.Drivers.AsNoTracking()
        .Where(driver => simIds.Contains(driver.SimDriverId))
        .ToDictionaryAsync(driver => driver.SimDriverId, driver => driver.Id, ct);

    private async Task NoteNamesAsync(IReadOnlyCollection<SeenName> seen, CancellationToken ct)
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
