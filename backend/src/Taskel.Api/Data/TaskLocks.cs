using Microsoft.EntityFrameworkCore;
using Taskel.Api.Models;

namespace Taskel.Api.Data;

/// <summary>
/// Makes changes that would get in each other's way happen one after the other. Held until the transaction ends, on
/// every server that uses the database. Always in this order: tasks, then a person's levels.
/// </summary>
public static class TaskLocks
{
    /// <summary>
    /// Waits until nobody else is changing these tasks, or those distributed from or together with them. To be called
    /// before the tasks are read, so that what is read is what the others left.
    /// </summary>
    public static async Task LockTasksAsync(this TaskelDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        RequireTransaction(db);
        var tasks = ids.ToArray();
        // The task a distribution started from stands for all its copies.
        var roots = await db.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE up AS (
                SELECT "Id", "ParentTaskId" FROM tasks WHERE "Id" = ANY({tasks})
                UNION SELECT t."Id", t."ParentTaskId" FROM tasks t JOIN up ON t."Id" = up."ParentTaskId"
            )
            SELECT "Id" AS "Value" FROM up WHERE "ParentTaskId" IS NULL
            """).ToListAsync(ct);
        // In one order for everyone: two requests never each wait for what the other has.
        foreach (var root in roots.Select(r => r.ToString()).Order(StringComparer.Ordinal)) await LockAsync(db, "task:" + root, ct);
    }

    /// <summary>Waits until nobody else is giving this person's tasks their priority levels.</summary>
    public static Task LockLevelsAsync(this TaskelDbContext db, Guid personId, CancellationToken ct) => LockAsync(db, "levels:" + personId, ct);

    /// <summary>
    /// Keeps the task, its copies and the task it came from as they are until the transaction ends: for something that
    /// cannot be undone, like an email, right before saving them. Fails when one was changed since it was read.
    /// </summary>
    public static async Task ReserveAsync(this TaskelDbContext db, TaskItem task, CancellationToken ct)
    {
        RequireTransaction(db);
        await db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM tasks
            WHERE "Id" = {task.Id} OR "ParentTaskId" = {task.Id} OR "Id" = {task.ParentTaskId}
            ORDER BY "Id" FOR NO KEY UPDATE
            """).ToListAsync(ct);
        var read = task.Distributions.Append(task).ToDictionary(t => t.Id, t => t.Version);
        var now = await db.Tasks.AsNoTracking().Where(t => t.Id == task.Id || t.ParentTaskId == task.Id)
            .ToDictionaryAsync(t => t.Id, t => t.Version, ct);
        if (now.Count != read.Count || now.Any(t => read.GetValueOrDefault(t.Key) != t.Value))
            throw new DbUpdateConcurrencyException("The task was changed while it was being completed.");
    }

    private static async Task LockAsync(TaskelDbContext db, string what, CancellationToken ct)
    {
        RequireTransaction(db);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({what}, 0))", ct);
    }

    private static void RequireTransaction(TaskelDbContext db)
    {
        // Without one the lock would end with the command that took it.
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Locks are held by a transaction: begin one first.");
    }
}
