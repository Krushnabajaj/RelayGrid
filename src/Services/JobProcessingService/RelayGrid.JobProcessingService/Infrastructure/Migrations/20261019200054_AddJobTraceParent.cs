using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.JobProcessingService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobTraceParent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "trace_parent",
                schema: "jobs",
                table: "jobs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "trace_parent",
                schema: "jobs",
                table: "jobs");
        }
    }
}
