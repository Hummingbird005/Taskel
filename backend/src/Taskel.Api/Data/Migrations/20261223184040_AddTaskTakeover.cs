using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskTakeover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "TakenOverAt",
                table: "tasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TakenOverFromId",
                table: "tasks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TakenOverHow",
                table: "tasks",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_tasks_TakenOverFromId",
                table: "tasks",
                column: "TakenOverFromId");

            migrationBuilder.AddForeignKey(
                name: "FK_tasks_users_TakenOverFromId",
                table: "tasks",
                column: "TakenOverFromId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tasks_users_TakenOverFromId",
                table: "tasks");

            migrationBuilder.DropIndex(
                name: "IX_tasks_TakenOverFromId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "TakenOverAt",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "TakenOverFromId",
                table: "tasks");

            migrationBuilder.DropColumn(
                name: "TakenOverHow",
                table: "tasks");
        }
    }
}
