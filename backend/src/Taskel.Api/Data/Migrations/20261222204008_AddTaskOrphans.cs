using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskOrphans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrphanedDepartment",
                table: "tasks",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OrphanedSince",
                table: "tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tasks_OrphanedSince",
                table: "tasks",
                column: "OrphanedSince",
                filter: "\"OrphanedSince\" IS NOT NULL");

            // Tasks whose creator already moved or left (since the moves of PR 16) while someone else held them.
            migrationBuilder.Sql("""
                UPDATE tasks t SET "OrphanedSince" = r."RevokedAt", "OrphanedDepartment" = t."Department"
                FROM task_revocations r
                WHERE r."TaskId" = t."Id" AND r."UserId" = t."UserId"
                  AND NOT t."IsCompleted" AND t."ReassignFromId" IS NULL
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tasks_OrphanedSince",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "OrphanedDepartment",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "OrphanedSince",
                table: "tasks");
        }
    }
}
