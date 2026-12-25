using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <summary>Administrators keep what they had; their role becomes the ordinary one, until they are made managers too.</summary>
    public partial class AdminApartFromRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAdmin",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);
            migrationBuilder.Sql("""UPDATE users SET "IsAdmin" = TRUE, "Role" = 0 WHERE "Role" = 2;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // One role again: administrators who were managers too are only administrators.
            migrationBuilder.Sql("""UPDATE users SET "Role" = 2 WHERE "IsAdmin";""");
            migrationBuilder.DropColumn(
                name: "IsAdmin",
                table: "users");
        }
    }
}
