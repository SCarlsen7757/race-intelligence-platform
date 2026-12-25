using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Sessions from when the length was on the layout have that length.</summary>
[Collection(PostgresCollection.Name)]
public sealed class SessionTrackLengthMigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Stored_sessions_get_the_length_of_their_layout_and_none_when_it_was_not_known()
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = new NpgsqlConnectionStringBuilder(fixture.ConnectionString) { Database = $"before_{Guid.NewGuid():N}" }.ConnectionString;
        await using var db = new RaceRoomDbContext(new DbContextOptionsBuilder<RaceRoomDbContext>().UseNpgsql(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync("20261225004749_DriverNames", ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO tracks (id, name) VALUES ('00000000-0000-0000-0000-0000000000aa', 'Suzuka');
            INSERT INTO track_layouts (id, track_id, name, length_meters) VALUES
                ('00000000-0000-0000-0000-00000000000a', '00000000-0000-0000-0000-0000000000aa', 'Grand Prix', 5807.25),
                ('00000000-0000-0000-0000-00000000000b', '00000000-0000-0000-0000-0000000000aa', 'East', 0);
            INSERT INTO sessions (id, track_layout_id, session_type, started_at) VALUES
                ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-00000000000a', 1, now()),
                ('00000000-0000-0000-0000-000000000002', '00000000-0000-0000-0000-00000000000a', 2, now()),
                ('00000000-0000-0000-0000-000000000003', '00000000-0000-0000-0000-00000000000b', 1, now()),
                ('00000000-0000-0000-0000-000000000004', NULL, 1, now());
            """, ct);

        await db.Database.MigrateAsync(ct);

        (await db.Sessions.OrderBy(session => session.Id).Select(session => session.LayoutLengthMeters).ToListAsync(ct))
            .ShouldBe([5807.25, 5807.25, null, null]);
        await db.Database.EnsureDeletedAsync(ct);
    }
}
