using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Absences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "AwayFrom",
                table: "users",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AwayUntil",
                table: "users",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SubstituteId",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "GivenById",
                table: "task_forwards",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "OnLeave",
                table: "task_forwards",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_users_SubstituteId",
                table: "users",
                column: "SubstituteId");

            migrationBuilder.CreateIndex(
                name: "IX_task_forwards_GivenById",
                table: "task_forwards",
                column: "GivenById");

            migrationBuilder.AddForeignKey(
                name: "FK_task_forwards_users_GivenById",
                table: "task_forwards",
                column: "GivenById",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_users_users_SubstituteId",
                table: "users",
                column: "SubstituteId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_task_forwards_users_GivenById",
                table: "task_forwards");

            migrationBuilder.DropForeignKey(
                name: "FK_users_users_SubstituteId",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_users_SubstituteId",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_task_forwards_GivenById",
                table: "task_forwards");

            migrationBuilder.DropColumn(
                name: "AwayFrom",
                table: "users");

            migrationBuilder.DropColumn(
                name: "AwayUntil",
                table: "users");

            migrationBuilder.DropColumn(
                name: "SubstituteId",
                table: "users");

            migrationBuilder.DropColumn(
                name: "GivenById",
                table: "task_forwards");

            migrationBuilder.DropColumn(
                name: "OnLeave",
                table: "task_forwards");
        }
    }
}
