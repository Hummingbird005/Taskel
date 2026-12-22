using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentMoves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ReassignFromId",
                table: "tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReassignSince",
                table: "tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "task_revocations",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_revocations", x => new { x.UserId, x.TaskId });
                    table.ForeignKey(
                        name: "FK_task_revocations_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_task_revocations_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tasks_ReassignFromId",
                table: "tasks",
                column: "ReassignFromId",
                filter: "\"ReassignFromId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_task_revocations_TaskId",
                table: "task_revocations",
                column: "TaskId");

            migrationBuilder.AddForeignKey(
                name: "FK_tasks_users_ReassignFromId",
                table: "tasks",
                column: "ReassignFromId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tasks_users_ReassignFromId",
                table: "tasks");

            migrationBuilder.DropTable(
                name: "task_revocations");

            migrationBuilder.DropIndex(
                name: "IX_tasks_ReassignFromId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "ReassignFromId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "ReassignSince",
                table: "tasks");
        }
    }
}
