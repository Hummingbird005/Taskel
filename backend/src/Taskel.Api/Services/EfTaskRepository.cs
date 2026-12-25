using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

public class EfTaskRepository(TaskelDbContext db) : ITaskRepository
{
    private IQueryable<TaskItem> WithDetails() =>
        db.Tasks
            .Include(t => t.Owner)
            .Include(t => t.Assignee)
            .Include(t => t.Group)
            .Include(t => t.Project).Include(t => t.Milestone).Include(t => t.TakenOverFrom)
            .Include(t => t.Forwards).ThenInclude(f => f.From)
            .Include(t => t.Forwards).ThenInclude(f => f.ToUser)
            .Include(t => t.Forwards).ThenInclude(f => f.ToGroup)
            .Include(t => t.Attachments).ThenInclude(a => a.UploadedBy)
            .Include(t => t.ParentTask)
            .Include(t => t.Distributions).ThenInclude(d => d.Assignee)
            .Include(t => t.Distributions).ThenInclude(d => d.Group)
            .AsSplitQuery();

    /// <summary>
    /// The ids of the tasks a user can reach, as a union of four lookups that each use an index: created by them,
    /// assigned to them, waiting unclaimed on one of their groups, passed on by them; less those revoked by a move. Written as one condition with
    /// OR, the same rule made PostgreSQL read every task in the table on each request.
    /// </summary>
    private IQueryable<Guid> VisibleIds(Guid userId) =>
        db.Tasks.Where(t => t.UserId == userId).Select(t => t.Id)
            .Union(db.Tasks.Where(t => t.AssigneeId == userId).Select(t => t.Id))
            .Union(from t in db.Tasks
                   join m in db.GroupMembers on t.GroupId equals (Guid?)m.GroupId
                   where m.UserId == userId && t.AssigneeId == null
                   select t.Id)
            .Union(db.TaskForwards.Where(f => f.FromUserId == userId).Select(f => f.TaskId))
            // Less what they left behind when they moved to another department.
            .Except(db.TaskRevocations.Where(r => r.UserId == userId).Select(r => r.TaskId));

    /// <summary>
    /// One task a user can open: one of their lists' (<see cref="VisibleIds"/>), or a task of a project they are in,
    /// which they may read. Project tasks stay out of the lists themselves: the project shows them.
    /// </summary>
    private IQueryable<TaskItem> VisibleTo(Guid userId)
    {
        var ids = VisibleIds(userId);
        var projects = ProjectPeople.ProjectsOf(db, userId);
        return WithDetails().Where(t => ids.Contains(t.Id) || (t.ProjectId != null && projects.Contains(t.ProjectId.Value)));
    }

    public Task<bool> CanOpenAsync(Guid userId, Guid id, CancellationToken ct = default)
    {
        var ids = VisibleIds(userId);
        var projects = ProjectPeople.ProjectsOf(db, userId);
        return db.Tasks.AnyAsync(t => t.Id == id && (ids.Contains(t.Id) || (t.ProjectId != null && projects.Contains(t.ProjectId.Value))), ct);
    }

    public async Task<IReadOnlyList<TaskItem>> GetProjectTasksAsync(Guid projectId, string? department, DateTime completedSince,
        CancellationToken ct = default)
    {
        var tasks = db.Tasks.Where(t => t.ProjectId == projectId && (!t.IsCompleted || (t.CompletedAt ?? t.CreatedAt) >= completedSince));
        if (department is not null) tasks = tasks.Where(t => Like.Lower(t.Department) == Like.Lower(department));
        return await DetailsOfAsync(await tasks.Select(t => t.Id).ToListAsync(ct), ct);
    }

    public async Task<IReadOnlyList<TaskItem>> GetAllAsync(Guid userId, DateTime completedSince, CancellationToken ct = default)
    {
        var visible = VisibleIds(userId);
        var ids = await db.Tasks
            .Where(t => visible.Contains(t.Id) && (!t.IsCompleted || (t.CompletedAt ?? t.CreatedAt) >= completedSince))
            .Select(t => t.Id).ToListAsync(ct);
        return await DetailsOfAsync(ids, ct);
    }

    public async Task<IReadOnlyList<TaskItem>> GetArchiveAsync(Guid userId, DateTime completedBefore, string? search, int limit,
        CancellationToken ct = default)
    {
        var visible = VisibleIds(userId);
        var archived = db.Tasks.Where(t => visible.Contains(t.Id) && t.IsCompleted && (t.CompletedAt ?? t.CreatedAt) < completedBefore);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            archived = archived.Where(t => EF.Functions.ILike(t.Title, pattern, "\\")
                                           || (t.Description != null && EF.Functions.ILike(t.Description, pattern, "\\")));
        }
        var ids = await archived
            .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt).ThenByDescending(t => t.Id)
            .Select(t => t.Id).Take(limit).ToListAsync(ct);
        var order = ids.Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
        return [.. (await DetailsOfAsync(ids, ct)).OrderBy(t => order[t.Id])];
    }

    /// <summary>
    /// The tasks with these ids and everything shown with them, in creation order. Each collection is read by the task
    /// ids themselves (<c>= ANY</c>, on its index): loaded as includes, the queries joined back to the tasks and
    /// PostgreSQL chose to read every forward in the table to find a handful.
    /// </summary>
    private async Task<List<TaskItem>> DetailsOfAsync(List<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var tasks = await db.Tasks.AsNoTracking()
            .Include(t => t.Owner).Include(t => t.Assignee).Include(t => t.Group).Include(t => t.ParentTask)
            .Include(t => t.Project).Include(t => t.Milestone).Include(t => t.TakenOverFrom)
            .Where(t => ids.Contains(t.Id)).OrderBy(t => t.CreatedAt).ToListAsync(ct);
        var forwards = (await db.TaskForwards.AsNoTracking()
                .Include(f => f.From).Include(f => f.ToUser).Include(f => f.ToGroup)
                .Where(f => ids.Contains(f.TaskId)).ToListAsync(ct))
            .ToLookup(f => f.TaskId);
        var attachments = (await db.Attachments.AsNoTracking()
                .Include(a => a.UploadedBy)
                .Where(a => ids.Contains(a.TaskId)).ToListAsync(ct))
            .ToLookup(a => a.TaskId);
        var copies = (await db.Tasks.AsNoTracking()
                .Include(c => c.Assignee).Include(c => c.Group)
                .Where(c => c.ParentTaskId != null && ids.Contains(c.ParentTaskId.Value)).ToListAsync(ct))
            .ToLookup(c => c.ParentTaskId!.Value);
        foreach (var task in tasks)
        {
            task.Forwards = [.. forwards[task.Id]];
            task.Attachments = [.. attachments[task.Id]];
            task.Distributions = [.. copies[task.Id]];
        }
        return tasks;
    }

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public Task<TaskItem?> GetAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        VisibleTo(userId).FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<TaskItem> AddAsync(TaskItem item, CancellationToken ct = default)
    {
        db.Tasks.Add(item);
        await db.SaveChangesAsync(ct);
        return await ReloadAsync(item.Id, ct);
    }

    public async Task SaveAsync(TaskItem item, CancellationToken ct = default)
    {
        await db.SaveChangesAsync(ct);
        await LoadDetailsAsync(item, ct);
    }

    public async Task DeleteAsync(TaskItem item, CancellationToken ct = default)
    {
        db.Tasks.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public Task<bool> UserExistsAsync(Guid userId, CancellationToken ct = default) =>
        db.Users.AnyAsync(u => u.Id == userId && u.LeftAt == null, ct);

    public Task<bool> GroupExistsAsync(Guid groupId, CancellationToken ct = default) =>
        db.Groups.AnyAsync(g => g.Id == groupId, ct);

    public async Task<IReadOnlySet<Guid>> GetGroupIdsAsync(Guid userId, CancellationToken ct = default)
    {
        // A block body on purpose: some compilers and IDEs reject the expression-bodied form here.
        return (await db.GroupMembers.Where(m => m.UserId == userId).Select(m => m.GroupId).ToListAsync(ct)).ToHashSet();
    }

    private Task<TaskItem> ReloadAsync(Guid id, CancellationToken ct) => WithDetails().FirstAsync(t => t.Id == id, ct);

    /// <summary>Loads the people, group and forwards of a tracked task after they changed.</summary>
    private async Task LoadDetailsAsync(TaskItem item, CancellationToken ct)
    {
        var entry = db.Entry(item);
        await entry.Reference(t => t.Owner).LoadAsync(ct);
        if (item.AssigneeId is null) item.Assignee = null;
        else await entry.Reference(t => t.Assignee).LoadAsync(ct);
        if (item.GroupId is null) item.Group = null;
        else await entry.Reference(t => t.Group).LoadAsync(ct);
        await entry.Collection(t => t.Forwards).Query()
            .Include(f => f.From).Include(f => f.ToUser).Include(f => f.ToGroup)
            .LoadAsync(ct);
        await entry.Collection(t => t.Attachments).Query().Include(a => a.UploadedBy).LoadAsync(ct);
        if (item.ParentTaskId is not null) await entry.Reference(t => t.ParentTask).LoadAsync(ct);
        if (item.ProjectId is null) item.Project = null;
        else await entry.Reference(t => t.Project).LoadAsync(ct);
        if (item.MilestoneId is null) item.Milestone = null;
        else await entry.Reference(t => t.Milestone).LoadAsync(ct);
        await entry.Collection(t => t.Distributions).Query().Include(d => d.Assignee).Include(d => d.Group).LoadAsync(ct);
    }

    public Task<bool> IsFileSharedAsync(string storedName, CancellationToken ct = default) =>
        db.Attachments.AnyAsync(a => a.StoredName == storedName, ct);
}
