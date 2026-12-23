using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace RaceIntelligence.Identity.Migrations;

/// <inheritdoc />
public partial class _20260820161559_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "admin",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                normalized_user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                password_hash = table.Column<string>(type: "text", nullable: false),
                security_stamp = table.Column<string>(type: "text", nullable: true),
                concurrency_stamp = table.Column<string>(type: "text", nullable: true),
                phone_number = table.Column<string>(type: "text", nullable: true),
                phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                access_failed_count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "person",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                display_name = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_person", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "admin_claim",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                admin_id = table.Column<Guid>(type: "uuid", nullable: false),
                claim_type = table.Column<string>(type: "text", nullable: true),
                claim_value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin_claim", x => x.id);
                table.ForeignKey(
                    name: "FK_admin_claim_admin_admin_id",
                    column: x => x.admin_id,
                    principalTable: "admin",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "admin_login",
            columns: table => new
            {
                login_provider = table.Column<string>(type: "text", nullable: false),
                provider_key = table.Column<string>(type: "text", nullable: false),
                provider_display_name = table.Column<string>(type: "text", nullable: true),
                admin_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin_login", x => new { x.login_provider, x.provider_key });
                table.ForeignKey(
                    name: "FK_admin_login_admin_admin_id",
                    column: x => x.admin_id,
                    principalTable: "admin",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "admin_token",
            columns: table => new
            {
                admin_id = table.Column<Guid>(type: "uuid", nullable: false),
                login_provider = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin_token", x => new { x.admin_id, x.login_provider, x.name });
                table.ForeignKey(
                    name: "FK_admin_token_admin_admin_id",
                    column: x => x.admin_id,
                    principalTable: "admin",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "collector_key",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                label = table.Column<string>(type: "text", nullable: false),
                digest = table.Column<byte[]>(type: "bytea", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_collector_key", x => x.id);
                table.ForeignKey(
                    name: "FK_collector_key_person_person_id",
                    column: x => x.person_id,
                    principalTable: "person",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "person_sim_alias",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                sim_key = table.Column<string>(type: "text", nullable: false),
                sim_driver_id = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_person_sim_alias", x => x.id);
                table.ForeignKey(
                    name: "FK_person_sim_alias_person_person_id",
                    column: x => x.person_id,
                    principalTable: "person",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "upload_permission",
            columns: table => new
            {
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                sim_key = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_upload_permission", x => new { x.person_id, x.sim_key });
                table.ForeignKey(
                    name: "FK_upload_permission_person_person_id",
                    column: x => x.person_id,
                    principalTable: "person",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_admin_normalized_email",
            table: "admin",
            column: "normalized_email");

        migrationBuilder.CreateIndex(
            name: "ix_admin_normalized_user_name",
            table: "admin",
            column: "normalized_user_name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_admin_claim_admin_id",
            table: "admin_claim",
            column: "admin_id");

        migrationBuilder.CreateIndex(
            name: "IX_admin_login_admin_id",
            table: "admin_login",
            column: "admin_id");

        migrationBuilder.CreateIndex(
            name: "IX_collector_key_digest",
            table: "collector_key",
            column: "digest",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_collector_key_person_id",
            table: "collector_key",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_person_display_name",
            table: "person",
            column: "display_name");

        migrationBuilder.CreateIndex(
            name: "IX_person_sim_alias_person_id",
            table: "person_sim_alias",
            column: "person_id");

        migrationBuilder.CreateIndex(
            name: "IX_person_sim_alias_sim_key_sim_driver_id",
            table: "person_sim_alias",
            columns: new[] { "sim_key", "sim_driver_id" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "admin_claim");

        migrationBuilder.DropTable(
            name: "admin_login");

        migrationBuilder.DropTable(
            name: "admin_token");

        migrationBuilder.DropTable(
            name: "collector_key");

        migrationBuilder.DropTable(
            name: "person_sim_alias");

        migrationBuilder.DropTable(
            name: "upload_permission");

        migrationBuilder.DropTable(
            name: "admin");

        migrationBuilder.DropTable(
            name: "person");
    }
}
