using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>What was recorded before every driver had an id is still there, unless it is not known who drove.</summary>
[Collection(PostgresCollection.Name)]
public sealed class DriverNamesMigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Recorded_sessions_keep_their_drivers_and_names_and_nothing_changes_when_there_is_a_car_without_an_id()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        var ct = TestContext.Current.CancellationToken;
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = $"before_{Guid.NewGuid():N}" }.ConnectionString;
        await using var db = new RaceRoomDbContext(new DbContextOptionsBuilder<RaceRoomDbContext>().UseNpgsql(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync("20261224202212_AllowJoining", ct);

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO game_versions (id, game_version, api_version_major, api_version_minor, connector_version, first_seen_at)
            VALUES ('00000000-0000-0000-0000-0000000000ff', '1', 1, 0, 'test', now());
            INSERT INTO drivers (id, sim_driver_id, display_name, created_at) VALUES
                ('00000000-0000-0000-0000-00000000000a', '1234567', 'Danny', now()),
                ('00000000-0000-0000-0000-00000000000b', NULL, 'Dan', now()),
                ('00000000-0000-0000-0000-00000000000c', '7654321', '7654321', now());

            CREATE TEMPORARY TABLE old (id uuid, day int, driver uuid, uploader uuid, player text, details jsonb);
            INSERT INTO old VALUES
                ('00000000-0000-0000-0000-000000000001', 1, '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-0000000000e1', 'Dan', '{{"vehicle": {{"userId": 1234567, "slotId": 3}}}}'),
                ('00000000-0000-0000-0000-000000000002', 3, '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-0000000000e1', 'Danny', NULL),
                ('00000000-0000-0000-0000-000000000003', 2, '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-0000000000e1', 'Dan', NULL),
                ('00000000-0000-0000-0000-000000000004', 4, '00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-0000000000e2', 'Dan', NULL),
                ('00000000-0000-0000-0000-000000000005', 5, '00000000-0000-0000-0000-00000000000c', '00000000-0000-0000-0000-0000000000e2', NULL, NULL),
                -- Offline, and the old version took them for their namesake.
                ('00000000-0000-0000-0000-000000000006', 6, '00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-0000000000e2', 'Danny', '{{"vehicle": {{"userId": -1, "slotId": 3}}}}'),
                ('00000000-0000-0000-0000-000000000007', 9999, '00000000-0000-0000-0000-00000000000c', '00000000-0000-0000-0000-0000000000e2', 'Early', NULL);
            INSERT INTO sessions (id, session_type, started_at) SELECT id, 1, '2026-12-01'::timestamptz + day * interval '1 day' FROM old;
            INSERT INTO session_entries (session_id, entry_number, display_name, finish_status, earlier_best_sector_times_ms, started_again, last_seen_at_utc)
            SELECT id, 1, coalesce(player, ''), -1, '{{}}'::real[], false, '2026-12-01'::timestamptz FROM old
            UNION ALL SELECT id, 2, 'Danny', -1, '{{}}'::real[], false, '2026-12-01'::timestamptz FROM old;
            INSERT INTO recordings (id, session_id, entry_number, clock_ahead, game_version_id, driver_id, player_name, uploader_id, driver_mismatch, capabilities, schema_version, details, started_at)
            SELECT id, id, 1, '0', '00000000-0000-0000-0000-0000000000ff', driver, player, uploader, false, 0, 1, details, '2026-12-01'::timestamptz + day * interval '1 day' FROM old;
            -- Taken for the same car by the name: one of another driver, and one of somebody unknown.
            INSERT INTO recordings (id, session_id, entry_number, clock_ahead, game_version_id, driver_id, player_name, uploader_id, driver_mismatch, capabilities, schema_version, details, started_at)
            SELECT added.id, session_id, entry_number, clock_ahead, game_version_id, added.driver, player_name, uploader_id, driver_mismatch, capabilities, schema_version, details, started_at
            FROM recordings JOIN (VALUES
                ('00000000-0000-0000-0000-000000000005'::uuid, '00000000-0000-0000-0000-000000000008'::uuid, '00000000-0000-0000-0000-00000000000a'::uuid),
                ('00000000-0000-0000-0000-000000000002'::uuid, '00000000-0000-0000-0000-000000000009'::uuid, '00000000-0000-0000-0000-00000000000b'::uuid)
            ) added (of, id, driver) ON added.of = recordings.id;
            """, ct);

        // Those that were offline, the others in every session, and the two that were taken for one.
        (await Should.ThrowAsync<PostgresException>(() => db.Database.MigrateAsync(ct))).MessageText.ShouldStartWith("12 cars in 7 sessions were stored without one driver");
        (await db.Database.GetPendingMigrationsAsync(ct)).ShouldHaveSingleItem();
        (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM session_entries WHERE display_name = 'Danny'").SingleAsync(ct)).ShouldBe(9);

        await db.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM recordings WHERE right(id::text, 1) IN ('3', '4', '6', '8', '9');
            DELETE FROM session_entries WHERE entry_number = 2 OR right(session_id::text, 1) IN ('3', '4', '6');
            DELETE FROM sessions WHERE right(id::text, 1) IN ('3', '4', '6');
            """, ct);
        await db.Database.MigrateAsync(ct);

        var known = Guid.Parse("00000000-0000-0000-0000-00000000000a");
        var nameless = Guid.Parse("00000000-0000-0000-0000-00000000000c");
        var sessions = await new SessionReadRepository(db).ListAsync(10, before: null, layoutId: null, ct);
        sessions.Reverse().Select(session => session.Recordings.Single()).Select(recording => (recording.DriverId, recording.DriverName))
            .ShouldBe([(known, "Danny"), (known, "Danny"), (nameless, "Early"), (nameless, "Early")]);
        (await db.DriverNames.OrderBy(name => name.Name).ToListAsync(ct)).Select(name => (name.DriverId, name.Name, name.FirstSeenAt.Day, name.LastSeenAt.Day))
            .ShouldBe([(known, "Dan", 2, 2), (known, "Danny", 4, 4), (nameless, "Early", DateTime.UtcNow.Day, DateTime.UtcNow.Day)]);
        (await db.Drivers.CountAsync(ct)).ShouldBe(2);
        sessions.Single(session => session.StartedAtUtc.Day == 2 && session.StartedAtUtc.Year == 2026).Recordings.Single().Details!.Value.GetRawText().ShouldBe("""{"vehicle": {"slotId": 3}}""", StringCompareShould.IgnoreLineEndings);

        await db.Database.EnsureDeletedAsync(ct);
    }
}
