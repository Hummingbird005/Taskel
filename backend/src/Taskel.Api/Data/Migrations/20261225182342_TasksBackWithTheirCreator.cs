using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taskel.Api.Data.Migrations
{
    /// <summary>
    /// Tasks a manager gave back to whoever created them were kept as assigned to them, so they were listed under
    /// Delegate instead of among their own.
    /// </summary>
    public partial class TasksBackWithTheirCreator : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // One taken from a group by its creator keeps both, so that it can go back to the group.
            migrationBuilder.Sql("""UPDATE tasks SET "AssigneeId" = NULL WHERE "AssigneeId" = "UserId" AND "GroupId" IS NULL;""");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
