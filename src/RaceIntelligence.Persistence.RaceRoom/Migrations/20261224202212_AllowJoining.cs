using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaceIntelligence.Persistence.RaceRoom.Migrations;

/// <summary>
/// Lets the ingest API delete what is left over when two sessions become one. Only what sessions share: telemetry
/// and recordings can still not be deleted.
/// </summary>
/// <remarks>
/// Here and not in <c>deploy/create-database.sh</c>, because that runs before there are tables and can only give a
/// right on all of them. The login has a name of its own on every server, so it is found by what it already may.
/// </remarks>
public partial class _20261224202212_AllowJoining : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        """
        DO $$
        DECLARE writer record;
        BEGIN
            IF to_regclass('recordings') IS NULL THEN
                RAISE EXCEPTION 'This database is from before 24 December 2026. Convert it with tools/split-sessions.sql first.';
            END IF;

            FOR writer IN
                SELECT grantee FROM information_schema.role_table_grants
                WHERE table_schema = current_schema() AND table_name = 'recordings' AND privilege_type = 'INSERT'
                    AND grantee NOT IN (current_user, 'PUBLIC')
            LOOP
                EXECUTE format('GRANT DELETE ON sessions, session_entries, laps, pit_visits, timing_snapshots TO %I', writer.grantee);
            END LOOP;
        END $$;
        """);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
