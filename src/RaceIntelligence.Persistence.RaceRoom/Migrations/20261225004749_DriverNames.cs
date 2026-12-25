using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaceIntelligence.Persistence.RaceRoom.Migrations;

/// <summary>
/// Knows every driver by the simulator's id, with their names in a table of their own. A migration of its own and not
/// a change to the first, because there are recorded sessions by now that are worth keeping.
/// </summary>
/// <remarks>
/// It stops and changes nothing when there are cars that were stored without the id of a driver, because it can't be known
/// afterwards whether a player or the computer drove them. So it does when two recordings of one car name two drivers.
/// </remarks>
public partial class _20261225004749_DriverNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "driver_names",
            columns: table => new
            {
                driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_driver_names", x => new { x.driver_id, x.name });
                table.ForeignKey(
                    name: "FK_driver_names_drivers_driver_id",
                    column: x => x.driver_id,
                    principalTable: "drivers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddColumn<Guid>(
            name: "driver_id",
            table: "session_entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.Sql(
            """
            -- Somebody without an id could be tied to a driver with the same name, who uploads with another key. The details
            -- say what the game gave, except for simulated drivers. A mismatch is only found when it gave an id.
            UPDATE session_entries entry SET driver_id = driver.id
            FROM recordings recording JOIN drivers driver ON driver.id = recording.driver_id
            WHERE driver.sim_driver_id IS NOT NULL
              AND (recording.driver_mismatch OR coalesce(recording.details #>> '{vehicle,userId}', driver.sim_driver_id) = driver.sim_driver_id)
              AND recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number;

            -- Two recordings of one car were put together by the name, and can be of two drivers.
            DO $$
            DECLARE cars bigint; races bigint;
            BEGIN
                SELECT count(*), count(DISTINCT entry.session_id) INTO cars, races FROM session_entries entry
                WHERE entry.driver_id IS NULL OR EXISTS (
                    SELECT FROM recordings recording LEFT JOIN drivers driver ON driver.id = recording.driver_id
                    WHERE recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number
                      AND (driver.id IS DISTINCT FROM entry.driver_id
                        OR NOT (recording.driver_mismatch OR coalesce(recording.details #>> '{vehicle,userId}', driver.sim_driver_id) = driver.sim_driver_id)));
                IF cars > 0 THEN
                    RAISE EXCEPTION '% cars in % sessions were stored without one driver who has an id. Nothing was changed. Remove those cars or sessions first, or start with an empty database.', cars, races;
                END IF;
            END $$;

            -- As now, a clock that is ahead does not decide on the newest name.
            INSERT INTO driver_names (driver_id, name, first_seen_at, last_seen_at)
            SELECT entry.driver_id, btrim(seen.name), least(min(recording.started_at), now()), least(max(recording.started_at), now())
            FROM recordings recording
            JOIN session_entries entry ON entry.session_id = recording.session_id AND entry.entry_number = recording.entry_number
            CROSS JOIN LATERAL (VALUES (recording.player_name), (entry.display_name)) seen (name)
            WHERE entry.driver_id IS NOT NULL AND btrim(seen.name) <> ''
            GROUP BY 1, 2;

            -- It is of use to nobody there, and everybody who can open the session could read it.
            UPDATE recordings SET details = details #- '{vehicle,userId}' WHERE details #> '{vehicle,userId}' IS NOT NULL;
            """);

        migrationBuilder.AlterColumn<Guid>(
            name: "driver_id",
            table: "session_entries",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);

        migrationBuilder.DropColumn(
            name: "display_name",
            table: "session_entries");

        migrationBuilder.DropForeignKey(
            name: "FK_recordings_drivers_driver_id",
            table: "recordings");

        migrationBuilder.DropIndex(
            name: "IX_recordings_driver_id",
            table: "recordings");

        migrationBuilder.DropIndex(
            name: "IX_drivers_display_name",
            table: "drivers");

        migrationBuilder.DropColumn(
            name: "driver_id",
            table: "recordings");

        migrationBuilder.DropColumn(
            name: "player_name",
            table: "recordings");

        migrationBuilder.DropColumn(
            name: "display_name",
            table: "drivers");

        // Nobody drove with these any more.
        migrationBuilder.Sql("DELETE FROM drivers WHERE sim_driver_id IS NULL;");

        migrationBuilder.AlterColumn<string>(
            name: "sim_driver_id",
            table: "drivers",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

        // Until now only players had an id.
        migrationBuilder.AddColumn<bool>(
            name: "is_computer",
            table: "drivers",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_session_entries_driver_id",
            table: "session_entries",
            column: "driver_id");

        migrationBuilder.AddForeignKey(
            name: "FK_session_entries_drivers_driver_id",
            table: "session_entries",
            column: "driver_id",
            principalTable: "drivers",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The names that were on each recording are gone. Restore a backup instead.");
}
