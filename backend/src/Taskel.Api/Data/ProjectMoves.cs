using Microsoft.EntityFrameworkCore;
using Taskel.Api.Models;

namespace Taskel.Api.Data;

/// <summary>
/// People leaving a project. Taken out of it, someone leaves behind the open project tasks they hold: these wait in
/// their department's <b>De realocat</b> list, as after a move, and they no longer see them. Replaced by someone else,
/// everything they held and created in the project goes to that person.
/// </summary>
public static class ProjectMoves
{
    /// <summary>Everyone in the project now, by id: the lead, the members and the members of its groups.</summary>
    public static async Task<HashSet<Guid>> PeopleAsync(TaskelDbContext db, Guid projectId, CancellationToken ct)
    {
        var people = await db.ProjectMembers.Where(m => m.ProjectId == projectId).Select(m => m.UserId)
            .Union(from pg in db.ProjectGroups
                   join gm in db.GroupMembers on pg.GroupId equals gm.GroupId
                   where pg.ProjectId == projectId
                   select gm.UserId)
            .ToListAsync(ct);
        var lead = await db.Projects.Where(p => p.Id == projectId).Select(p => p.LeadId).FirstOrDefaultAsync(ct);
        var all = people.ToHashSet();
        if (lead is { } id) all.Add(id);
        return all;
    }

    /// <summary>
    /// Someone is no longer in the project: the open project tasks they hold wait to be reassigned (those waiting on a
    /// group still wait there), and they lose them. Returns how many.
    /// </summary>
    public static async Task<int> LeaveAsync(TaskelDbContext db, Guid projectId, Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var held = await db.Tasks
            .Where(t => t.ProjectId == projectId && !t.IsCompleted && t.ReassignFromId == null
                        && (t.AssigneeId == userId || (t.AssigneeId == null && t.GroupId == null && t.UserId == userId)))
            .Select(t => t.Id)
            .ToListAsync(ct);
        if (held.Count == 0) return 0;
        await db.Tasks.Where(t => held.Contains(t.Id)).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.ReassignFromId, userId)
            .SetProperty(t => t.ReassignSince, now), ct);
        await RevokeAsync(db, userId, held, now, ct);
        return held.Count;
    }

    /// <summary>Takes these tasks away from someone, as a move does.</summary>
    public static async Task RevokeAsync(TaskelDbContext db, Guid userId, IReadOnlyCollection<Guid> taskIds, DateTime now,
        CancellationToken ct)
    {
        var already = await db.TaskRevocations.Where(r => r.UserId == userId && taskIds.Contains(r.TaskId)).Select(r => r.TaskId)
            .ToListAsync(ct);
        db.TaskRevocations.AddRange(taskIds.Except(already).Select(id => new TaskRevocation { UserId = userId, TaskId = id, RevokedAt = now }));
        await db.SaveChangesAsync(ct);
    }
}
