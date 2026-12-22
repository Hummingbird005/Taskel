using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserSearchText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "users",
                type: "text",
                nullable: false,
                computedColumnSql: "lower(translate(coalesce(\"DisplayName\", \"Email\") || chr(1) || \"Email\", 'ĂÂÎȘŞȚŢÁÀÄÉÈËÍÏÓÖÚÜÇăâîșşțţáàäéèëíïóöúüç', 'AAISSTTAAAEEEIIOOUUCaaissttaaaeeeiioouuc'))",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "users");
        }
    }
}
