using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AbsenceSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AwaySetAt",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            // Leaves already set: nothing is redirected before their first day.
            migrationBuilder.Sql("""UPDATE users SET "AwaySetAt" = "AwayFrom"::timestamp AT TIME ZONE 'Europe/Bucharest' WHERE "AwayFrom" IS NOT NULL""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AwaySetAt",
                table: "users");
        }
    }
}
