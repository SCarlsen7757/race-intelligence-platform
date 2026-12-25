using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaceIntelligence.Persistence.RaceRoom.Migrations;

/// <summary>
/// Knows every driver by the simulator's id, with their names in a table of their own. A migration of its own and not
/// a change to the first, because there are recorded sessions by now that are worth keeping.
/// </summary>
/// <remarks>
/// Other drivers in the sessions that are already stored have no id, so those stay known by their name in the session.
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
            UPDATE session_entries entry SET driver_id = driver.id
            FROM recordings recording JOIN drivers driver ON driver.id = recording.driver_id
            WHERE driver.sim_driver_id IS NOT NULL
              AND recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number;

            -- Driven without an id, by somebody whose id is known from another recording of the same uploader.
            UPDATE session_entries entry SET driver_id = known.driver_id
            FROM recordings recording
            JOIN (
                SELECT recording.uploader_id, btrim(recording.player_name) AS name, min(driver.id::text)::uuid AS driver_id
                FROM recordings recording JOIN drivers driver ON driver.id = recording.driver_id
                WHERE driver.sim_driver_id IS NOT NULL
                GROUP BY 1, 2
                HAVING count(DISTINCT driver.id) = 1
            ) known ON known.uploader_id = recording.uploader_id AND known.name = btrim(recording.player_name) AND known.name <> ''
            WHERE entry.driver_id IS NULL
              AND recording.session_id = entry.session_id AND recording.entry_number = entry.entry_number;

            INSERT INTO driver_names (driver_id, name, first_seen_at, last_seen_at)
            SELECT entry.driver_id, btrim(recording.player_name), min(recording.started_at), max(recording.started_at)
            FROM recordings recording
            JOIN session_entries entry ON entry.session_id = recording.session_id AND entry.entry_number = recording.entry_number
            WHERE entry.driver_id IS NOT NULL AND btrim(recording.player_name) <> ''
            GROUP BY 1, 2;

            -- It is of use to nobody there, and everybody who can open the session could read it.
            UPDATE recordings SET details = details #- '{vehicle,userId}' WHERE details #> '{vehicle,userId}' IS NOT NULL;
            """);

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

        // Their name is on the car in the session.
        migrationBuilder.Sql("DELETE FROM drivers WHERE sim_driver_id IS NULL;");

        migrationBuilder.AlterColumn<string>(
            name: "sim_driver_id",
            table: "drivers",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);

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
