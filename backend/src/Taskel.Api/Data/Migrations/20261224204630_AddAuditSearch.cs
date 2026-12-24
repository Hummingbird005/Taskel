using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "audit_log",
                type: "text",
                nullable: false,
                computedColumnSql: "lower(translate(coalesce(\"ActorName\", '') || chr(1) || coalesce(\"TargetName\", '') || chr(1) || coalesce(\"IpAddress\", '') || chr(1) || coalesce(jsonb_path_query_array(\"Changes\", '$[*].from')::text, '') || chr(1) || coalesce(jsonb_path_query_array(\"Changes\", '$[*].to')::text, ''), 'ĂÂÎȘŞȚŢÁÀÄÉÈËÍÏÓÖÚÜÇăâîșşțţáàäéèëíïóöúüç', 'AAISSTTAAAEEEIIOOUUCaaissttaaaeeeiioouuc'))",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "audit_log");
        }
    }
}
