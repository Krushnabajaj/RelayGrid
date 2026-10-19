using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.WebhookService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSigningSecretsAndAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "payload",
                schema: "webhooks",
                table: "outbox",
                type: "json",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "jsonb");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "previous_secret_expires_at",
                schema: "webhooks",
                table: "endpoints",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "previous_signing_secret_encrypted",
                schema: "webhooks",
                table: "endpoints",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "signing_secret_encrypted",
                schema: "webhooks",
                table: "endpoints",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "delivery_attempts",
                schema: "webhooks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    replay_generation = table.Column<int>(type: "integer", nullable: false),
                    attempt_number = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: true),
                    duration_ms = table.Column<int>(type: "integer", nullable: false),
                    error_kind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    response_snippet = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    superseded = table.Column<bool>(type: "boolean", nullable: false),
                    trace_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_delivery_attempts", x => x.id);
                    table.ForeignKey(
                        name: "fk_delivery_attempts_deliveries_delivery_id",
                        column: x => x.delivery_id,
                        principalSchema: "webhooks",
                        principalTable: "deliveries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempts_delivery_id_replay_generation_attempt_num",
                schema: "webhooks",
                table: "delivery_attempts",
                columns: new[] { "delivery_id", "replay_generation", "attempt_number" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_attempts_tenant_id_finished_at",
                schema: "webhooks",
                table: "delivery_attempts",
                columns: new[] { "tenant_id", "finished_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delivery_attempts",
                schema: "webhooks");

            migrationBuilder.DropColumn(
                name: "previous_secret_expires_at",
                schema: "webhooks",
                table: "endpoints");

            migrationBuilder.DropColumn(
                name: "previous_signing_secret_encrypted",
                schema: "webhooks",
                table: "endpoints");

            migrationBuilder.DropColumn(
                name: "signing_secret_encrypted",
                schema: "webhooks",
                table: "endpoints");

            migrationBuilder.AlterColumn<string>(
                name: "payload",
                schema: "webhooks",
                table: "outbox",
                type: "jsonb",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "json");
        }
    }
}
