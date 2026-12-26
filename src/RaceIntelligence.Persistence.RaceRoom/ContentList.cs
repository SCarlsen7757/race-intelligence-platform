using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace RaceIntelligence.Persistence.RaceRoom;

/// <summary>
/// RaceRoom's own list of its cars, liveries and tracks. Its developer publishes it as <c>r3e-data.json</c>, and the game
/// only sends the ids in it.
/// </summary>
public static class ContentList
{
    /// <summary>
    /// Puts a list in the tables, and returns how many rows changed. Nothing that is not in the list is deleted, because
    /// sessions can point at it.
    /// </summary>
    /// <remarks>
    /// Uploads add what they miss at the same time, see <see cref="Repositories.ContentRepository"/>. Both write the tables in
    /// the same order, and the rows of each by their ids, so that they wait for each other instead of getting stuck.
    /// </remarks>
    public static async Task<int> ImportAsync(RaceRoomDbContext db, JsonElement list, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('content list', 0))", ct).ConfigureAwait(false);

        // What the game calls a track stays, so that it has the same name live and stored. The game has named those that somebody drove on.
        var tracks = Part("tracks");
        var changed = await WriteAsync($"""
            INSERT INTO tracks (id, name)
            SELECT "Id", btrim("Name")
            FROM jsonb_each({tracks}::jsonb), jsonb_to_record(value) AS track ("Id" int, "Name" text)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET name = excluded.name
            WHERE tracks.name IS NULL OR (tracks.name <> excluded.name AND NOT EXISTS (
                SELECT FROM sessions JOIN track_layouts ON track_layouts.id = track_layout_id WHERE track_id = tracks.id))
            """).ConfigureAwait(false);
        var layouts = Part("layouts");
        changed += await WriteAsync($"""
            INSERT INTO track_layouts (id, track_id, name, max_vehicles)
            SELECT "Id", "Track", btrim("Name"), "MaxNumberOfVehicles"
            FROM jsonb_each({layouts}::jsonb), jsonb_to_record(value) AS layout ("Id" int, "Track" int, "Name" text, "MaxNumberOfVehicles" int)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET
                track_id = excluded.track_id,
                name = CASE WHEN track_layouts.name IS NULL OR NOT EXISTS (SELECT FROM sessions WHERE track_layout_id = track_layouts.id)
                    THEN excluded.name ELSE track_layouts.name END,
                max_vehicles = excluded.max_vehicles
            WHERE (track_layouts.track_id, track_layouts.max_vehicles) IS DISTINCT FROM (excluded.track_id, excluded.max_vehicles)
                OR track_layouts.name IS NULL
                OR (track_layouts.name <> excluded.name AND NOT EXISTS (SELECT FROM sessions WHERE track_layout_id = track_layouts.id))
            """).ConfigureAwait(false);

        var classes = Part("classes");
        changed += await WriteAsync($"""
            INSERT INTO car_classes (id, name, performance_index)
            SELECT "Id", btrim("Name"), "PerformanceIndex"
            FROM jsonb_each({classes}::jsonb), jsonb_to_record(value) AS class ("Id" int, "Name" text, "PerformanceIndex" int)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET name = excluded.name, performance_index = excluded.performance_index
            WHERE (car_classes.name, car_classes.performance_index) IS DISTINCT FROM (excluded.name, excluded.performance_index)
            """).ConfigureAwait(false);
        var manufacturers = Part("manufacturers");
        changed += await WriteAsync($"""
            INSERT INTO manufacturers (id, name)
            SELECT "Id", btrim("Name")
            FROM jsonb_each({manufacturers}::jsonb), jsonb_to_record(value) AS manufacturer ("Id" int, "Name" text)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET name = excluded.name
            WHERE manufacturers.name IS DISTINCT FROM excluded.name
            """).ConfigureAwait(false);
        var cars = Part("cars");
        changed += await WriteAsync($"""
            INSERT INTO cars (id, name, brand, car_class_id, manufacturer_id)
            SELECT "Id", btrim("Name"), btrim("BrandName"), "Class", "CarManufacturer"
            FROM jsonb_each({cars}::jsonb), jsonb_to_record(value) AS car ("Id" int, "Name" text, "BrandName" text, "Class" int, "CarManufacturer" int)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET
                name = excluded.name, brand = excluded.brand, car_class_id = excluded.car_class_id, manufacturer_id = excluded.manufacturer_id
            WHERE (cars.name, cars.brand, cars.car_class_id, cars.manufacturer_id)
                IS DISTINCT FROM (excluded.name, excluded.brand, excluded.car_class_id, excluded.manufacturer_id)
            """).ConfigureAwait(false);
        var teams = Part("teams");
        changed += await WriteAsync($"""
            INSERT INTO teams (id, name, type)
            SELECT "Id", btrim("Name"), "Type"
            FROM jsonb_each({teams}::jsonb), jsonb_to_record(value) AS team ("Id" int, "Name" text, "Type" text)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET name = excluded.name, type = excluded.type
            WHERE (teams.name, teams.type) IS DISTINCT FROM (excluded.name, excluded.type)
            """).ConfigureAwait(false);
        var liveries = Part("liveries");
        changed += await WriteAsync($"""
            INSERT INTO liveries (id, name, car_id, team_id, team_name)
            SELECT "Id", btrim("Name"), "Car", "Team", btrim("TeamName")
            FROM jsonb_each({liveries}::jsonb), jsonb_to_record(value) AS livery ("Id" int, "Name" text, "Car" int, "Team" int, "TeamName" text)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET
                name = excluded.name, car_id = excluded.car_id, team_id = excluded.team_id, team_name = excluded.team_name
            WHERE (liveries.name, liveries.car_id, liveries.team_id, liveries.team_name)
                IS DISTINCT FROM (excluded.name, excluded.car_id, excluded.team_id, excluded.team_name)
            """).ConfigureAwait(false);
        // Only now, because a car and its liveries point at each other.
        changed += await WriteAsync($"""
            UPDATE cars SET default_livery_id = "DefaultLivery"
            FROM jsonb_each({cars}::jsonb), jsonb_to_record(value) AS car ("Id" int, "DefaultLivery" int)
            WHERE cars.id = "Id" AND cars.default_livery_id IS DISTINCT FROM "DefaultLivery"
            """).ConfigureAwait(false);

        changed += await WriteAsync($"""
            INSERT INTO listed_drivers (id, forename, surname)
            SELECT DISTINCT ON ("Id") "Id", btrim("Forename"), btrim("Surname")
            FROM jsonb_each({liveries}::jsonb), jsonb_to_recordset(value -> 'drivers') AS driver ("Id" int, "Forename" text, "Surname" text)
            ORDER BY "Id"
            ON CONFLICT (id) DO UPDATE SET forename = excluded.forename, surname = excluded.surname
            WHERE (listed_drivers.forename, listed_drivers.surname) IS DISTINCT FROM (excluded.forename, excluded.surname)
            """).ConfigureAwait(false);
        changed += await WriteAsync($"""
            WITH listed AS (
                SELECT (value ->> 'Id')::int AS livery_id, ARRAY(SELECT (driver ->> 'Id')::int FROM jsonb_array_elements(value -> 'drivers') AS driver) AS driver_ids
                FROM jsonb_each({liveries}::jsonb))
            DELETE FROM livery_drivers USING listed
            WHERE livery_drivers.livery_id = listed.livery_id AND listed_driver_id <> ALL (driver_ids)
            """).ConfigureAwait(false);
        changed += await WriteAsync($"""
            INSERT INTO livery_drivers (livery_id, listed_driver_id)
            SELECT (value ->> 'Id')::int, "Id"
            FROM jsonb_each({liveries}::jsonb), jsonb_to_recordset(value -> 'drivers') AS driver ("Id" int)
            ORDER BY 1, 2
            ON CONFLICT DO NOTHING
            """).ConfigureAwait(false);

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return changed;

        string Part(string name) => list.GetProperty(name).GetRawText();

        Task<int> WriteAsync(FormattableString sql) => db.Database.ExecuteSqlAsync(sql, ct);
    }
}
