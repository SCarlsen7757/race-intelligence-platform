using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace RaceIntelligence.Persistence.RaceRoom;

public static class ReadOnlyDatabase
{
    /// <summary>Adds the database for a service that never writes to it.</summary>
    /// <remarks>
    /// The deployed login can only read. In development there is one login for everything, so the database is told as
    /// well, or a write by mistake would only be noticed on the server.
    /// </remarks>
    public static IServiceCollection AddReadOnlyRaceRoomDatabase(this IServiceCollection services, string connectionString)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString);
        database.Options = $"{database.Options} -c default_transaction_read_only=on".TrimStart();
        services.AddHealthChecks().AddDbContextCheck<RaceRoomDbContext>();
        return services.AddDbContext<RaceRoomDbContext>(options => options
            .UseNpgsql(database.ConnectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
    }
}
