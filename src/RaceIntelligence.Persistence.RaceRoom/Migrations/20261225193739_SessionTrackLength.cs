using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RaceIntelligence.Persistence.RaceRoom.Migrations;

/// <summary>
/// Keeps the length of the layout with each session. It was kept from the first session on a layout, so it was wrong for
/// every session after an update of the simulator that changed it.
/// </summary>
public partial class _20261225193739_SessionTrackLength : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<double>(
            name: "layout_length_meters",
            table: "sessions",
            type: "double precision",
            nullable: true);

        // The only length that is known of them. Zero or less meant that there was none.
        migrationBuilder.Sql(
            """
            UPDATE sessions session SET layout_length_meters = layout.length_meters
            FROM track_layouts layout
            WHERE layout.id = session.track_layout_id AND layout.length_meters > 0;
            """);

        migrationBuilder.DropColumn(
            name: "length_meters",
            table: "track_layouts");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("A layout has room for one length, and its sessions can have several. Restore a backup instead.");
}
