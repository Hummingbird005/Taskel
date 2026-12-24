using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Taskel.Api.Audit;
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
    public static List<GivenTask> Prepare(TaskelDbContext db)
    {
        var given = new List<GivenTask>();
        foreach (var entry in db.ChangeTracker.Entries<TaskItem>())
        {
            var task = entry.Entity;
            if (entry.State == EntityState.Added)
            {
                if (task.AssigneeId is not null || task.GroupId is not null) given.Add(new(task.Id, task.AssigneeId, task.GroupId, null));
                continue;
            }
            if (entry.State != EntityState.Modified) continue;
            var newOwner = Changed(entry, t => t.UserId);
            var handed = Changed(entry, t => t.AssigneeId) || Changed(entry, t => t.GroupId) || newOwner;
            if (handed && (task.AssigneeId is not null || task.GroupId is not null || newOwner))
                given.Add(new(task.Id, task.AssigneeId, task.GroupId, newOwner ? task.UserId : null));
            if (task.ReassignFromId is not null && (handed || task.IsCompleted))
            {
                task.ReassignFromId = null;
                task.ReassignSince = null;
            }
            // A new creator, or done: it no longer waits for one.
            if (task.OrphanedSince is not null && (newOwner || task.IsCompleted))
            {
                task.OrphanedSince = null;
                task.OrphanedDepartment = null;
            }
        }
        return given;
    }

    /// <summary>A task given (again) to someone who had lost it with a move: they see it again.</summary>
    public static async Task RestoreAsync(TaskelDbContext db, List<GivenTask> given, CancellationToken ct)
    {
        foreach (var (taskId, assigneeId, groupId, ownerId) in given)
        {
            await db.TaskRevocations
                .Where(r => r.TaskId == taskId
                            && (r.UserId == assigneeId || r.UserId == ownerId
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

            var (waiting, created) = await LeaveBehindAsync(db, userId, from.Trim(), GroupKind.App, ct);
            moves.Add(new DepartmentMove(userId, from.Trim(), to?.Trim(), waiting, Created: created));
        }
        return moves;
    }

    /// <summary>
    /// Someone left the organization: as for a move, everything they had stays behind, they leave every group and
    /// their API tokens are revoked. Their open tasks wait in their department's list (the administrators', when they
    /// had none).
    /// </summary>
    public static async Task<DepartmentMove> LeaveAsync(TaskelDbContext db, User user, CancellationToken ct)
    {
        var department = string.IsNullOrWhiteSpace(user.Department) ? null : user.Department.Trim();
        var (waiting, created) = await LeaveBehindAsync(db, user.Id, department, null, ct);
        // Not a bulk delete: the audit log records each revocation from the save.
        db.ApiTokens.RemoveRange(await db.ApiTokens.Where(t => t.UserId == user.Id).ToListAsync(ct));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Some were revoked by their owner in the meantime; the others still have to go.
            foreach (var gone in ex.Entries) gone.State = EntityState.Detached;
            await db.SaveChangesAsync(ct);
        }
        // Out of their projects; one they led waits for a new lead.
        var name = AuditTrail.NameOf(user);
        await RecordedAsync(db, async () =>
        {
            foreach (var project in await db.Projects.AsNoTracking()
                         .Where(p => p.LeadId == user.Id || p.Members.Any(m => m.UserId == user.Id))
                         .Select(p => new { p.Id, p.Name, Led = p.LeadId == user.Id, Member = p.Members.Any(m => m.UserId == user.Id) }).ToListAsync(ct))
            {
                var changes = new List<AuditChange>();
                if (project.Led) changes.Add(new AuditChange("lead", name));
                if (project.Member) changes.Add(new AuditChange("membersRemoved", To: name));
                db.Audit.Add(AuditActions.ProjectUpdated, targetType: AuditTargets.Project, targetId: project.Id, targetName: project.Name,
                    via: db.Audit.Following, changes: changes);
            }
            await db.ProjectMembers.Where(m => m.UserId == user.Id).ExecuteDeleteAsync(ct);
            await db.Projects.Where(p => p.LeadId == user.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.LeadId, (Guid?)null), ct);
        }, ct);
        return new DepartmentMove(user.Id, department ?? "", null, waiting, Left: true, Created: created);
    }

    /// <summary>
    /// What a move and a departure share. Returns how many open tasks now wait to be reassigned, and how many of those
    /// they created and gave to others now wait for a new creator.
    /// </summary>
    /// <param name="from">The department they leave, whose managers handle both lists (null: the administrators).</param>
    private static async Task<(int Waiting, int Created)> LeaveBehindAsync(
        TaskelDbContext db, Guid userId, string? from, GroupKind? onlyKind, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        // The open tasks they hold wait for the old department's manager. Those waiting on a group still wait there.
        var waiting = await db.Tasks
            .Where(t => !t.IsCompleted && t.ReassignFromId == null
                        && (t.AssigneeId == userId || (t.AssigneeId == null && t.GroupId == null && t.UserId == userId)))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.ReassignFromId, userId)
                .SetProperty(t => t.ReassignSince, now), ct);

        // What they created and someone else holds, or a group waits on, needs a new creator to get the answer.
        var created = await db.Tasks
            .Where(t => !t.IsCompleted && t.UserId == userId && t.ReassignFromId == null && t.OrphanedSince == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.OrphanedSince, now)
                .SetProperty(t => t.OrphanedDepartment, from), ct);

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

        // Groups made in Taskel belong to a department's way of working; directory groups follow the directory,
        // except for someone leaving, who leaves them all.
        await RecordedAsync(db, async () =>
        {
            var left = await db.Groups.AsNoTracking()
                .Where(g => (onlyKind == null || g.Kind == onlyKind) && g.Members.Any(m => m.UserId == userId))
                .Select(g => new { g.Id, g.Name }).ToListAsync(ct);
            if (left.Count == 0) return;
            var name = AuditTrail.NameOf(await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct));
            foreach (var group in left)
            {
                db.Audit.Add(AuditActions.GroupUpdated, targetType: AuditTargets.Group, targetId: group.Id, targetName: group.Name,
                    via: db.Audit.Following, changes: [new AuditChange("membersRemoved", To: name)]);
            }
            var ids = left.Select(g => g.Id).ToList();
            await db.GroupMembers.Where(m => m.UserId == userId && ids.Contains(m.GroupId)).ExecuteDeleteAsync(ct);
        }, ct);
        return (waiting, created);
    }

    /// <summary>
    /// A bulk write, which the audit log cannot see in a save, together with the entries that record it: in one
    /// transaction, so both are kept or neither.
    /// </summary>
    private static async Task RecordedAsync(TaskelDbContext db, Func<Task> write, CancellationToken ct)
    {
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await write();
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    private static bool Changed<T>(EntityEntry<TaskItem> entry, System.Linq.Expressions.Expression<Func<TaskItem, T>> property)
    {
        var p = entry.Property(property);
        return p.IsModified && !EqualityComparer<T>.Default.Equals(p.OriginalValue, p.CurrentValue);
    }
}

/// <summary>
/// Someone who moved from one department to another (none, for <see cref="To"/>), or left the organization
/// (<see cref="Left"/>; <see cref="From"/> is empty when they had no department), leaving tasks to reassign.
/// </summary>
/// <param name="Created">Open tasks they created and someone else holds, now waiting for a new creator.</param>
public record DepartmentMove(Guid UserId, string From, string? To, int Waiting, bool Left = false, int Created = 0);

/// <summary>A task given to a person, a group or a new creator in a save: their access to it comes back.</summary>
public record GivenTask(Guid TaskId, Guid? AssigneeId, Guid? GroupId, Guid? OwnerId);
