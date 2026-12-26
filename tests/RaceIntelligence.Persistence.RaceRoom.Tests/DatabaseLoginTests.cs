using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaceIntelligence.Containers.TestSupport;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;
using Testcontainers.PostgreSql;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>
/// The logins that <c>deploy/create-database.sh</c> makes for a real server. Everywhere else in the
/// tests the administrator is used, so a missing right would only show up after a deployment.
/// </summary>
public sealed class DatabaseLoginTests : IAsyncLifetime
{
    private const string Password = "test";

    private PostgreSqlContainer _postgres = null!;
    private string? _skipReason;

    public async ValueTask InitializeAsync()
    {
        try
        {
            _postgres = new PostgreSqlBuilder("postgres:19").Build();
            await _postgres.StartAsync();
        }
        catch (Exception ex) when (ContainerRuntime.IsMissing())
        {
            _skipReason = $"Docker is not running: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }

    [Fact]
    public async Task Each_login_can_do_its_own_work_and_no_more()
    {
        Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
        // Twice, because it runs again on every deployment.
        await CreateDatabaseAsync();
        await CreateDatabaseAsync();
        await using (var owner = Context("owner"))
        {
            await owner.Database.MigrateAsync();
        }

        // Everything an ingest API does, telemetry through a temporary table included.
        await using var writer = Context("writer");
        await ContentList.ImportAsync(writer, PostgresFixture.List);
        await writer.Database.ExecuteSqlAsync($"INSERT INTO livery_drivers SELECT 12472, min(id) FROM listed_drivers");
        (await ContentList.ImportAsync(writer, PostgresFixture.List)).ShouldBe(1, "a name that is not on the livery goes");
        var recordingId = await SampleFactory.CreateRecordingAsync(writer);
        for (var twice = 0; twice < 2; twice++)
        {
            (await new DriverRepository(writer).PutAsync([new SeenDriver("1", "Dan", DateTimeOffset.UtcNow)], names: [])).Count.ShouldBe(1);
        }

        await using var source = NpgsqlDataSource.Create(ConnectionString("writer"));
        var telemetry = new NpgsqlTelemetryWriter(source);
        var written = await telemetry.WriteAsync(recordingId, SampleFactory.TelemetryBatch(recordingId, 5), CancellationToken.None);
        written.Inserted.ShouldBe(5);
        (await new RecordingWriter(writer).UpdateAsync(recordingId, new RecordingUpdate(DateTimeOffset.UtcNow), CancellationToken.None))
            .ShouldBeTrue();
        foreach (var table in new[] { "recordings", "recording_entries", "telemetry_samples", "timing_cars", "drivers", "driver_names", "tracks" })
        {
            await ShouldBeRefusedAsync("writer", $"DELETE FROM {table}");
        }

        // What is left over when two sessions become one.
        foreach (var table in new[] { "laps", "pit_visits", "timing_snapshots", "session_entries", "sessions" })
        {
            await using var delete = source.CreateCommand($"DELETE FROM {table} WHERE false");
            await delete.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            await ShouldBeRefusedAsync("reader", $"DELETE FROM {table}");
        }

        await ShouldBeRefusedAsync("writer", "DROP TABLE sessions");

        await using var reader = Context("reader");
        (await SampleFactory.ReadRecordingAsync(reader, recordingId)).HasTelemetry.ShouldBeTrue();
        await ShouldBeRefusedAsync("reader", "UPDATE driver_names SET name = 'Someone else'");
        await ShouldBeRefusedAsync("reader", "CREATE TABLE notes (id int)");
        await ShouldBeRefusedAsync("reader", "CREATE TEMPORARY TABLE notes (id int)");
    }

    [Fact]
    public async Task One_games_login_cannot_open_another_games_database()
    {
        Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
        await CreateDatabaseAsync();
        await CreateDatabaseAsync("another-game");

        var refused = await Should.ThrowAsync<PostgresException>(async () =>
        {
            await using var connection = new NpgsqlConnection(ConnectionString("writer", "another-game"));
            await connection.OpenAsync();
        });

        refused.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }

    private async Task CreateDatabaseAsync(string database = "raceroom")
    {
        var script = Path.Combine(AppContext.BaseDirectory, "create-database.sh");
        await _postgres.CopyAsync(await File.ReadAllBytesAsync(script), "/create-database.sh");
        var result = await _postgres.ExecAsync(
        [
            "env", $"DATABASE={database}", $"OWNER_PASSWORD={Password}", $"WRITER_PASSWORD={Password}", $"READER_PASSWORD={Password}",
            "WRITER_GRANTS=SELECT, INSERT, UPDATE", $"PGUSER={PostgreSqlBuilder.DefaultUsername}", "sh", "/create-database.sh",
        ]);
        result.ExitCode.ShouldBe(0, result.Stderr);
        result.Stderr.ShouldBeEmpty();
    }

    private async Task ShouldBeRefusedAsync(string login, string sql)
    {
        await using var source = NpgsqlDataSource.Create(ConnectionString(login));
        await using var command = source.CreateCommand(sql);

        var refused = await Should.ThrowAsync<PostgresException>(command.ExecuteNonQueryAsync());

        refused.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege, sql);
    }

    private RaceRoomDbContext Context(string login) =>
        new(new DbContextOptionsBuilder<RaceRoomDbContext>().UseNpgsql(ConnectionString(login)).Options);

    private string ConnectionString(string login, string database = "raceroom") =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString())
        {
            Database = database,
            Username = $"raceroom_{login}",
            Password = Password,
        }.ConnectionString;
}
