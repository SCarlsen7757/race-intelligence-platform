using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Adds the cars, liveries and tracks of an upload that RaceRoom's list doesn't have yet.</summary>
/// <remarks>
/// They get no name, except a track. The next <see cref="ContentList"/> fills that in. Uploads run at the same time and meet
/// the same cars, so each writes them in the same order, and after the drivers.
/// </remarks>
public sealed class ContentRepository(RaceRoomDbContext db)
{
    private readonly ILogger _logger = db.GetService<ILoggerFactory>().CreateLogger<ContentRepository>();

    /// <summary>
    /// Makes sure that the layout of a session has a row, with the names that the game gives. Returns its id, or null when the
    /// game didn't give one.
    /// </summary>
    /// <remarks>Call it in a transaction.</remarks>
    public async Task<int?> PutLayoutAsync(SessionInfo session, CancellationToken ct)
    {
        if (SimIdConverter.Parse(session.SimLayoutId) is not { } layoutId)
        {
            _logger.LogWarning("{Track}, {Layout} has no id that RaceRoom can have: '{LayoutId}'. The session is stored without a track.",
                session.TrackName, session.LayoutName, session.SimLayoutId);
            return null;
        }

        var trackId = SimIdConverter.Parse(session.SimTrackId);
        if (trackId is not null)
        {
            var trackName = NameOrNull(session.TrackName);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO tracks (id, name) VALUES ({trackId}, {trackName})
                ON CONFLICT (id) DO UPDATE SET name = excluded.name
                WHERE excluded.name IS NOT NULL AND tracks.name IS DISTINCT FROM excluded.name
                """, ct).ConfigureAwait(false);
        }

        var layoutName = NameOrNull(session.LayoutName);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO track_layouts (id, track_id, name) VALUES ({layoutId}, {trackId}, {layoutName})
            ON CONFLICT (id) DO UPDATE SET
                name = coalesce(excluded.name, track_layouts.name), track_id = coalesce(track_layouts.track_id, excluded.track_id)
            WHERE (excluded.name IS NOT NULL AND track_layouts.name IS DISTINCT FROM excluded.name)
                OR (track_layouts.track_id IS NULL AND excluded.track_id IS NOT NULL)
            """, ct).ConfigureAwait(false);
        return layoutId;
    }

    /// <summary>Makes sure that the cars and liveries of these entries have a row, and notes in the log what the list has otherwise.</summary>
    /// <param name="entries">With the ids that <see cref="WithKnownIds"/> leaves.</param>
    /// <param name="ct">Cancels it.</param>
    /// <remarks>Call it in a transaction, and once. A second call could break the order.</remarks>
    public async Task PutCarsAsync(IReadOnlyCollection<SessionEntry> entries, CancellationToken ct)
    {
        var cars = entries.Where(entry => entry.SimCarId is not null).GroupBy(entry => Number(entry.SimCarId))
            .Select(same => (
                Id: same.Key,
                ClassId: same.Select(entry => SimIdConverter.Parse(entry.SimCarClassId)).FirstOrDefault(id => id is not null),
                ManufacturerId: same.Select(entry => SimIdConverter.Parse(entry.SimManufacturerId)).FirstOrDefault(id => id is not null)))
            .OrderBy(car => car.Id).ToList();
        if (entries.Count == 0)
        {
            return;
        }

        var ids = cars.Select(car => car.Id).ToArray();
        var (classes, manufacturers) = (cars.Select(car => car.ClassId).ToArray(), cars.Select(car => car.ManufacturerId).ToArray());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO car_classes (id) SELECT DISTINCT id FROM unnest({classes}) AS id WHERE id IS NOT NULL ORDER BY id
            ON CONFLICT DO NOTHING
            """, ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO manufacturers (id) SELECT DISTINCT id FROM unnest({manufacturers}) AS id WHERE id IS NOT NULL ORDER BY id
            ON CONFLICT DO NOTHING
            """, ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO cars (id, car_class_id, manufacturer_id)
            SELECT id, class_id, manufacturer_id FROM unnest({ids}, {classes}, {manufacturers}) AS car (id, class_id, manufacturer_id) ORDER BY id
            ON CONFLICT (id) DO UPDATE SET
                car_class_id = coalesce(cars.car_class_id, excluded.car_class_id), manufacturer_id = coalesce(cars.manufacturer_id, excluded.manufacturer_id)
            WHERE (cars.car_class_id IS NULL AND excluded.car_class_id IS NOT NULL) OR (cars.manufacturer_id IS NULL AND excluded.manufacturer_id IS NOT NULL)
            """, ct).ConfigureAwait(false);

        var liveries = entries.Where(entry => entry.SimLiveryId is not null).DistinctBy(entry => entry.SimLiveryId).ToList();
        var (liveryIds, carIds) = (liveries.Select(entry => Number(entry.SimLiveryId)).ToArray(), liveries.Select(entry => SimIdConverter.Parse(entry.SimCarId)).ToArray());
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO liveries (id, car_id) SELECT id, car_id FROM unnest({liveryIds}, {carIds}) AS livery (id, car_id) ORDER BY id
            ON CONFLICT DO NOTHING
            """, ct).ConfigureAwait(false);

        var stored = await FindCarsAsync([.. cars.Select(car => Text(car.Id))], ct).ConfigureAwait(false);
        foreach (var car in cars.Where(car => stored[Text(car.Id)] is var row
            && ((car.ClassId is not null && car.ClassId != row.CarClassId) || (car.ManufacturerId is not null && car.ManufacturerId != row.ManufacturerId))))
        {
            var row = stored[Text(car.Id)];
            _logger.LogWarning(
                "RaceRoom's list has car {Car} in class {ListClass} by manufacturer {ListManufacturer}, but the game says class {Class} and manufacturer {Manufacturer}.",
                car.Id, row.CarClassId, row.ManufacturerId, car.ClassId, car.ManufacturerId);
        }
    }

    /// <summary>By their ids.</summary>
    public Task<Dictionary<string, Car>> FindCarsAsync(IReadOnlyCollection<string> ids, CancellationToken ct) =>
        db.Cars.AsNoTracking().Where(car => ids.Contains(car.Id)).ToDictionaryAsync(car => car.Id, ct);

    /// <summary>Leaves out ids that RaceRoom can't have, because there can be no row for them.</summary>
    public static SessionEntry WithKnownIds(SessionEntry entry) => entry with
    {
        SimCarId = SimIdConverter.Parse(entry.SimCarId) is { } car ? Text(car) : null,
        SimLiveryId = SimIdConverter.Parse(entry.SimLiveryId) is { } livery ? Text(livery) : null,
    };

    private static int Number(string? id) => SimIdConverter.Parse(id)!.Value;

    private static string Text(int id) => id.ToString(CultureInfo.InvariantCulture);

    private static string? NameOrNull(string name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();
}
