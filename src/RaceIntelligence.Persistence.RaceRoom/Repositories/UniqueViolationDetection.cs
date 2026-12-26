using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Tells that somebody else added the same row at the same moment from any other error of the database.</summary>
internal static class UniqueViolationDetection
{
    private const string UniqueViolationSqlState = "23505";

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="exception"/> was caused by a Postgres
    /// unique-constraint violation (SQLSTATE 23505), as opposed to any other failure.
    /// </summary>
    public static bool IsUniqueViolation(this DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: UniqueViolationSqlState };
}
