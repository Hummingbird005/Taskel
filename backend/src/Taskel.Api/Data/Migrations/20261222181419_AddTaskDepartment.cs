using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskDepartment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "tasks",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            // Existing tasks take the current department of the person responsible: the best that is known.
            migrationBuilder.Sql("""
                UPDATE tasks t SET "Department" = u."Department"
                FROM users u WHERE u."Id" = COALESCE(t."AssigneeId", t."UserId");
                """);
            // A department's open tasks, and its completed ones newest first (the archive). Departments are
            // compared without regard to case, hence lower().
            migrationBuilder.Sql("""
                CREATE INDEX "IX_tasks_Department_Open" ON tasks (lower("Department")) WHERE NOT "IsCompleted";
                CREATE INDEX "IX_tasks_Department_Completed" ON tasks (lower("Department"), COALESCE("CompletedAt", "CreatedAt") DESC, "Id" DESC) WHERE "IsCompleted";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX "IX_tasks_Department_Open";
                DROP INDEX "IX_tasks_Department_Completed";
                """);
            migrationBuilder.DropColumn(
                name: "Department",
                table: "tasks");
        }
    }
}
