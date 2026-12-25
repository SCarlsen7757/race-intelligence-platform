using Microsoft.EntityFrameworkCore;
using Npgsql;
using RaceIntelligence.Containers.TestSupport;
using Testcontainers.PostgreSql;

namespace RaceIntelligence.Identity.Tests.Support;

/// <summary>
/// Starts a single PostgreSQL Testcontainer for this assembly and applies the registry's migrations
/// to it once.
/// </summary>
/// <remarks>
/// Its own container rather than the telemetry suite's, mirroring the deployment: the registry lives
/// in a database of its own precisely so it does not share a lifetime with any simulator's store,
/// and a test fixture that put both schemas in one database would be testing an arrangement the
/// platform does not have.
/// <para>
/// Without Docker, everything here skips the test that uses it, so a test needs no guard of its own. Any other
/// failure fails the tests.
/// </para>
/// </remarks>
public sealed class IdentityPostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private IdentityApp? _app;
    private AdminClient? _admin;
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

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        try
        {
            _container = new PostgreSqlBuilder("postgres:19").Build();
            await _container.StartAsync().ConfigureAwait(false);

            await using var db = CreateContext();
            await db.Database.MigrateAsync().ConfigureAwait(false);

            _app = await StartAppAsync().ConfigureAwait(false);
            _admin = new AdminClient(await _app.CreateFirstAdminAsync().ConfigureAwait(false));
        }
        catch (Exception ex) when (ContainerRuntime.IsMissing())
        {
            _skipReason = $"Docker is not running: {ex.Message}";
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync().ConfigureAwait(false);
        }

        if (_container is not null)
        {
            await _container.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Creates a new <see cref="IdentityDbContext"/> against the running container.</summary>
    public IdentityDbContext CreateContext(string? connectionString = null)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(connectionString ?? ConnectionString)
            .Options;

        return new IdentityDbContext(options);
    }

    /// <summary>A signed-in admin on the app every test shares.</summary>
    internal AdminClient Admin()
    {
        SkipIfUnavailable();
        return _admin!;
    }

    /// <summary>The app every test shares.</summary>
    internal IdentityApp App()
    {
        SkipIfUnavailable();
        return _app!;
    }

    /// <summary>An app with an empty database, for a test about logins. The caller disposes it.</summary>
    internal async Task<IdentityApp> StartAppAsync(string? webRoot = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = $"identity_{Guid.NewGuid():N}" };

        // Migrating creates the database, as it does when the migration container runs.
        await using (var db = CreateContext(connection.ConnectionString))
        {
            await db.Database.MigrateAsync().ConfigureAwait(false);
        }

        var app = new IdentityApp(connection.ConnectionString, webRoot);
        app.StartServer();
        return app;
    }

    private void SkipIfUnavailable() => Assert.SkipUnless(_skipReason is null, _skipReason ?? "");
}

/// <summary>xunit collection wiring a single shared <see cref="IdentityPostgresFixture"/> across this assembly.</summary>
[CollectionDefinition(Name)]
public sealed class IdentityPostgresCollection : ICollectionFixture<IdentityPostgresFixture>
{
    /// <summary>The collection name test classes reference via <c>[Collection(IdentityPostgresCollection.Name)]</c>.</summary>
    public const string Name = "IdentityPostgres";
}
