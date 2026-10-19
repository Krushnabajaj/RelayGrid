using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RelayGrid.JobProcessingService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddJobEndpoint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "endpoint_id",
                schema: "jobs",
                table: "jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "ix_jobs_running_by_endpoint",
                schema: "jobs",
                table: "jobs",
                column: "endpoint_id",
                filter: "state = 'running'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_jobs_running_by_endpoint",
                schema: "jobs",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "endpoint_id",
                schema: "jobs",
                table: "jobs");
        }
    }
}
