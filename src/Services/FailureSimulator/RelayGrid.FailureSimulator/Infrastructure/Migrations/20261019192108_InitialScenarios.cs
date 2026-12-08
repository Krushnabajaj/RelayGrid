using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.FailureSimulator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialScenarios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "simulator");

            migrationBuilder.CreateTable(
                name: "scenarios",
                schema: "simulator",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    @params = table.Column<string>(name: "params", type: "jsonb", nullable: false),
                    signing_secret = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    verify_signature = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scenarios", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "received_requests",
                schema: "simulator",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    scenario_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    webhook_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    signature_valid = table.Column<bool>(type: "boolean", nullable: true),
                    sequence = table.Column<int>(type: "integer", nullable: true),
                    responded_status = table.Column<int>(type: "integer", nullable: true),
                    responded_after_ms = table.Column<int>(type: "integer", nullable: true),
                    body_bytes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_received_requests", x => x.id);
                    table.ForeignKey(
                        name: "fk_received_requests_scenarios_scenario_id",
                        column: x => x.scenario_id,
                        principalSchema: "simulator",
                        principalTable: "scenarios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_received_requests_scenario_id_received_at_id",
                schema: "simulator",
                table: "received_requests",
                columns: new[] { "scenario_id", "received_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_scenarios_expires_at",
                schema: "simulator",
                table: "scenarios",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_scenarios_tenant_id_created_at_id",
                schema: "simulator",
                table: "scenarios",
                columns: new[] { "tenant_id", "created_at", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "received_requests",
                schema: "simulator");

            migrationBuilder.DropTable(
                name: "scenarios",
                schema: "simulator");
        }
    }
}
