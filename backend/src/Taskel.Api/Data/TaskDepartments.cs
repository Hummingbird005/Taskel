using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Taskel.Api.Models;

namespace Taskel.Api.Data;

/// <summary>
/// Keeps <see cref="TaskItem.Department"/> right, on every save: an open task belongs to the department of the
/// person responsible for it (its assignee, else its creator, also while it waits on a group), and a completed one
/// stays in the department it was completed in. Doing it here, rather than in each action that assigns, forwards,
/// claims or completes, means no path can forget it.
/// </summary>
public static class TaskDepartments
{
    /// <summary>Whether a save involves tasks or users, and so needs <see cref="StampAsync"/>.</summary>
    public static bool HasWork(DbContext db) =>
        db.ChangeTracker.Entries().Any(e => e.Entity is TaskItem or User && e.State is EntityState.Added or EntityState.Modified);

    /// <summary>
    /// Sets the department of the tasks being added or changed, and returns the users whose department is changing,
    /// whose open tasks <see cref="FollowMovesAsync"/> moves after the save.
    /// </summary>
    public static async Task<List<(Guid UserId, string? Department)>> StampAsync(TaskelDbContext db, CancellationToken ct)
    {
        var entries = db.ChangeTracker.Entries<TaskItem>().Where(NeedsStamp).ToList();

        var moved = db.ChangeTracker.Entries<User>()
            .Where(e => e.State == EntityState.Modified && e.Property(u => u.Department).IsModified
                        && !string.Equals(e.Property(u => u.Department).OriginalValue, e.Entity.Department, StringComparison.Ordinal))
            .Select(e => (e.Entity.Id, e.Entity.Department))
            .ToList();
        if (entries.Count == 0) return moved;

        // People being saved now count as they are about to be; the others are read from the database.
        var departments = db.ChangeTracker.Entries<User>()
            .Where(e => e.State != EntityState.Deleted)
            .ToDictionary(e => e.Entity.Id, e => e.Entity.Department);
        var missing = entries.Select(e => ResponsibleFor(e.Entity)).Where(id => !departments.ContainsKey(id)).Distinct().ToList();
        if (missing.Count > 0)
        {
            var read = await db.Users.AsNoTracking()
                .Where(u => missing.Contains(u.Id))
                .Select(u => new { u.Id, u.Department })
                .ToListAsync(ct);
            foreach (var user in read) departments[user.Id] = user.Department;
        }

        foreach (var entry in entries)
            entry.Entity.Department = departments.GetValueOrDefault(ResponsibleFor(entry.Entity));
        return moved;
    }

    /// <summary>
    /// The open tasks of people who changed department go with them. Completed tasks stay where they were done.
    /// </summary>
    public static async Task FollowMovesAsync(TaskelDbContext db, List<(Guid UserId, string? Department)> moved, CancellationToken ct)
    {
        foreach (var (userId, department) in moved)
        {
            await db.Tasks
                .Where(t => !t.IsCompleted && (t.AssigneeId == userId || (t.AssigneeId == null && t.UserId == userId)))
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Department, department), ct);
        }
    }

    /// <summary>Whose department a task takes: its assignee, else its creator.</summary>
    public static Guid ResponsibleFor(TaskItem task) => task.AssigneeId ?? task.UserId;

    private static bool NeedsStamp(EntityEntry<TaskItem> entry)
    {
        if (entry.State == EntityState.Added) return true;
        if (entry.State != EntityState.Modified) return false;
        // A task completed before this save keeps the department it was completed in.
        if (entry.Entity.IsCompleted && entry.Property(t => t.IsCompleted).OriginalValue) return false;
        return entry.Property(t => t.AssigneeId).IsModified
               || entry.Property(t => t.UserId).IsModified
               || entry.Property(t => t.IsCompleted).IsModified;
    }
}
