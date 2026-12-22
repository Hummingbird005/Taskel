using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Taskel.Api.Models;

namespace Taskel.Api.Data;

/// <summary>
/// What happens when someone moves to another department, on whichever path the department changes (the
/// administrator's screen, a sign-in through Active Directory or Keycloak): the open tasks they held wait in the old
/// department's <b>De realocat</b> list for a manager to give them to someone else; they stop seeing every task they
/// had before the move, completed ones included; they leave the groups made in Taskel. Their completed work stays in
/// the old department's archive (<see cref="TaskDepartments"/>).
/// </summary>
public static class DepartmentMoves
{
    /// <summary>
    /// Before a save: a task given to someone, or completed, leaves the <b>De realocat</b> list. Returns the tasks
    /// being given to a person or a group, whose revocations <see cref="RestoreAsync"/> lifts after the save.
    /// </summary>
    public static List<(Guid TaskId, Guid? AssigneeId, Guid? GroupId)> Prepare(TaskelDbContext db)
    {
        var given = new List<(Guid, Guid?, Guid?)>();
        foreach (var entry in db.ChangeTracker.Entries<TaskItem>())
        {
            var task = entry.Entity;
            if (entry.State == EntityState.Added)
            {
                if (task.AssigneeId is not null || task.GroupId is not null) given.Add((task.Id, task.AssigneeId, task.GroupId));
                continue;
            }
            if (entry.State != EntityState.Modified) continue;
            var handed = Changed(entry, t => t.AssigneeId) || Changed(entry, t => t.GroupId);
            if (handed && (task.AssigneeId is not null || task.GroupId is not null)) given.Add((task.Id, task.AssigneeId, task.GroupId));
            if (task.ReassignFromId is not null && (handed || task.IsCompleted))
            {
                task.ReassignFromId = null;
                task.ReassignSince = null;
            }
        }
        return given;
    }

    /// <summary>A task given (again) to someone who had lost it with a move: they see it again.</summary>
    public static async Task RestoreAsync(TaskelDbContext db, List<(Guid TaskId, Guid? AssigneeId, Guid? GroupId)> given,
        CancellationToken ct)
    {
        foreach (var (taskId, assigneeId, groupId) in given)
        {
            await db.TaskRevocations
                .Where(r => r.TaskId == taskId
                            && (r.UserId == assigneeId
                                || (groupId != null && db.GroupMembers.Any(m => m.GroupId == groupId && m.UserId == r.UserId))))
                .ExecuteDeleteAsync(ct);
        }
    }

    /// <summary>
    /// After a save that changed people's departments. A first department, or the same one written differently, is
    /// not a move: the open tasks simply follow the person. Returns the real moves, for the email to the managers.
    /// </summary>
    public static async Task<List<DepartmentMove>> ApplyAsync(TaskelDbContext db, List<DepartmentChange> changes, CancellationToken ct)
    {
        var moves = new List<DepartmentMove>();
        foreach (var (userId, from, to) in changes)
        {
            if (string.IsNullOrWhiteSpace(from) || string.Equals(from.Trim(), to?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                await db.Tasks
                    .Where(t => !t.IsCompleted && t.ReassignFromId == null && (t.AssigneeId == userId || (t.AssigneeId == null && t.UserId == userId)))
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.Department, to), ct);
                continue;
            }

            var now = DateTime.UtcNow;
            // The open tasks they hold wait for the old department's manager. Those waiting on a group still wait there.
            var waiting = await db.Tasks
                .Where(t => !t.IsCompleted && t.ReassignFromId == null
                            && (t.AssigneeId == userId || (t.AssigneeId == null && t.GroupId == null && t.UserId == userId)))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.ReassignFromId, userId)
                    .SetProperty(t => t.ReassignSince, now), ct);

            // Everything they could reach until now, by the same rule as their task list.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO task_revocations ("UserId", "TaskId", "RevokedAt")
                SELECT {userId}, v.id, {now} FROM (
                    SELECT "Id" AS id FROM tasks WHERE "UserId" = {userId}
                    UNION SELECT "Id" FROM tasks WHERE "AssigneeId" = {userId}
                    UNION SELECT t."Id" FROM tasks t JOIN group_members m ON m."GroupId" = t."GroupId"
                          WHERE m."UserId" = {userId} AND t."AssigneeId" IS NULL
                    UNION SELECT "TaskId" FROM task_forwards WHERE "FromUserId" = {userId}
                ) v
                ON CONFLICT DO NOTHING
                """, ct);

            // Groups made in Taskel belong to a department's way of working; directory groups follow the directory.
            await db.GroupMembers
                .Where(m => m.UserId == userId && db.Groups.Any(g => g.Id == m.GroupId && g.Kind == GroupKind.App))
                .ExecuteDeleteAsync(ct);

            moves.Add(new DepartmentMove(userId, from.Trim(), to?.Trim(), waiting));
        }
        return moves;
    }

    private static bool Changed<T>(EntityEntry<TaskItem> entry, System.Linq.Expressions.Expression<Func<TaskItem, T>> property)
    {
        var p = entry.Property(property);
        return p.IsModified && !EqualityComparer<T>.Default.Equals(p.OriginalValue, p.CurrentValue);
    }
}

/// <summary>Someone who moved from one department to another (none, for <see cref="To"/>), leaving tasks to reassign.</summary>
public record DepartmentMove(Guid UserId, string From, string? To, int Waiting);
