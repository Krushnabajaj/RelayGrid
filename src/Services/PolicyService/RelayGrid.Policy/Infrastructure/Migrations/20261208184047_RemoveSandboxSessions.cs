using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.Policy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSandboxSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sandbox_sessions",
                schema: "policy");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sandbox_sessions",
                schema: "policy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sandbox_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_sandbox_sessions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "policy",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sandbox_sessions_tenant_id",
                schema: "policy",
                table: "sandbox_sessions",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_sandbox_sessions_token_hash",
                schema: "policy",
                table: "sandbox_sessions",
                column: "token_hash",
                unique: true);
        }
    }
}
