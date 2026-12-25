using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaceIntelligence.Containers.TestSupport;
using RaceIntelligence.Persistence.Core;
using Testcontainers.PostgreSql;

namespace RaceIntelligence.Persistence.RaceRoom.Tests.Support;

/// <summary>
/// Starts a single PostgreSQL Testcontainer for the whole test assembly (via
/// <see cref="PostgresCollection"/>) and applies migrations to it once.
/// </summary>
/// <remarks>
/// Without Docker, everything here skips the test that uses it, so a test needs no guard of its own. Any other
/// failure, or any failure at all on a build server, fails the tests.
/// </remarks>
public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private NpgsqlDataSource? _dataSource;
    private string? _skipReason;

    /// <summary>Connection string for the running container.</summary>
    public string ConnectionString
    {
        get
        {
            SkipIfUnavailable();
            return _container!.GetConnectionString();
        }
    }

    /// <summary>Shared data source for bulk-writer tests.</summary>
    public NpgsqlDataSource DataSource
    {
        get
        {
            SkipIfUnavailable();
            return _dataSource!;
        }
    }

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        try
        {
            _container = new PostgreSqlBuilder("postgres:19")
                .Build();

            await _container.StartAsync().ConfigureAwait(false);

            _dataSource = NpgsqlDataSource.Create(ConnectionString);

            await using var db = CreateContext();
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ContainerRuntime.IsMissing())
        {
            _skipReason = $"Docker is not running: {ex.Message}";
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Creates a new <see cref="RaceRoomDbContext"/> against the running container.</summary>
    public RaceRoomDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<RaceRoomDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new RaceRoomDbContext(options);
    }

    private void SkipIfUnavailable() => Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
}

/// <summary>xunit collection wiring a single shared <see cref="PostgresFixture"/> across all tests in this assembly.</summary>
[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    /// <summary>The collection name test classes reference via <c>[Collection(PostgresCollection.Name)]</c>.</summary>
    public const string Name = "Postgres";
}
