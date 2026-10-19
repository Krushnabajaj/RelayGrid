using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.WebhookService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInboxAndOutboxTracing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "last_error",
                schema: "webhooks",
                table: "outbox",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "trace_parent",
                schema: "webhooks",
                table: "outbox",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "inbox",
                schema: "webhooks",
                columns: table => new
                {
                    consumer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox", x => new { x.consumer, x.message_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_inbox_processed_at",
                schema: "webhooks",
                table: "inbox",
                column: "processed_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "inbox",
                schema: "webhooks");

            migrationBuilder.DropColumn(
                name: "last_error",
                schema: "webhooks",
                table: "outbox");

            migrationBuilder.DropColumn(
                name: "trace_parent",
                schema: "webhooks",
                table: "outbox");
        }
    }
}
