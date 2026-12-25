using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// What a user has read, as in a mail program: each task's last activity, and whether someone else did something on it
/// since the user last opened it.
/// </summary>
public class TaskInbox(TaskelDbContext db)
{
    /// <summary>The inbox state of each task, for <paramref name="userId"/>. The tasks' people and forwards must be loaded.</summary>
    public async Task<IReadOnlyDictionary<Guid, InboxStateResponse>> StatesAsync(
        Guid userId, IReadOnlyCollection<TaskItem> tasks, CancellationToken ct = default)
    {
        if (tasks.Count == 0) return new Dictionary<Guid, InboxStateResponse>();
        var ids = tasks.Select(t => t.Id).ToList();
        var since = await db.Users.Where(u => u.Id == userId).Select(u => u.InboxSince).FirstOrDefaultAsync(ct);
        var reads = await db.TaskReads.AsNoTracking()
            .Where(r => r.UserId == userId && ids.Contains(r.TaskId))
            .ToDictionaryAsync(r => r.TaskId, ct);
        // Messages about a distributed copy are kept on the task it came from, with the copy as the related task.
        var messages = await db.TaskMessages.AsNoTracking().Include(m => m.Author)
            .Where(m => ids.Contains(m.TaskId) || (m.RelatedTaskId != null && ids.Contains(m.RelatedTaskId.Value)))
            .ToListAsync(ct);
        var byTask = new Dictionary<Guid, List<TaskMessage>>();
        foreach (var message in messages)
        {
            Add(message.TaskId, message);
            if (message.RelatedTaskId is { } related && related != message.TaskId) Add(related, message);
        }

        return tasks.ToDictionary(t => t.Id, t => StateOf(t, userId, since,
            reads.GetValueOrDefault(t.Id), byTask.GetValueOrDefault(t.Id) ?? []));

        void Add(Guid taskId, TaskMessage message)
        {
            if (!byTask.TryGetValue(taskId, out var list)) byTask[taskId] = list = [];
            list.Add(message);
        }
    }

    public async Task<InboxStateResponse> StateAsync(Guid userId, TaskItem task, CancellationToken ct = default) =>
        (await StatesAsync(userId, [task], ct))[task.Id];

    /// <summary>Marks the task read now, or unread until the user opens it again.</summary>
    public async Task MarkAsync(Guid userId, Guid taskId, bool read, CancellationToken ct = default)
    {
        // One statement, so opening the same task twice at once cannot insert the row twice.
        var now = DateTime.UtcNow;
        if (read)
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO task_reads ("UserId", "TaskId", "ReadAt", "MarkedUnread") VALUES ({userId}, {taskId}, {now}, false)
                ON CONFLICT ("UserId", "TaskId") DO UPDATE SET "ReadAt" = EXCLUDED."ReadAt", "MarkedUnread" = false
                """, ct);
        else
            // Never opened: read as of the inbox's start, so only the mark makes it unread.
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO task_reads ("UserId", "TaskId", "ReadAt", "MarkedUnread")
                SELECT {userId}, {taskId}, u."InboxSince", true FROM users u WHERE u."Id" = {userId}
                ON CONFLICT ("UserId", "TaskId") DO UPDATE SET "MarkedUnread" = true
                """, ct);
    }

    internal static InboxStateResponse StateOf(
        TaskItem task, Guid userId, DateTime since, TaskRead? read, IReadOnlyList<TaskMessage> messages)
    {
        var activities = new List<(Guid? AuthorId, InboxActivity Activity)>
        {
            (task.UserId, new InboxActivity(InboxActivityKind.Created, null, Summary(task.Owner), null, task.CreatedAt))
        };
        foreach (var forward in task.Forwards)
            // A step made because of a leave is news to everyone but whoever gave the task.
            activities.Add((forward.OnLeave ? forward.GivenById : forward.FromUserId, new InboxActivity(
                forward.IsReturn ? InboxActivityKind.Returned
                    : forward.HandedOver ? InboxActivityKind.HandedOver
                    : forward.OnLeave ? InboxActivityKind.OnLeave : InboxActivityKind.Forwarded, null, Summary(forward.From),
                forward.Note, forward.At)));
        // Whoever had the task completed it or put it on hold: the assignee, or the creator when nobody else had it.
        var holderId = task.AssigneeId ?? task.UserId;
        var holder = task.AssigneeId is null ? task.Owner : task.Assignee;
        if (task.IsCompleted && task.CompletedAt is { } completedAt)
            activities.Add((holderId, new InboxActivity(
                InboxActivityKind.Completed, null, Summary(holder), task.CompletionResponse, completedAt)));
        if (!task.IsCompleted && task.WaitingSince is { } waitingSince)
            activities.Add((holderId, new InboxActivity(
                InboxActivityKind.Waiting, null, Summary(holder), task.WaitingReason, waitingSince)));
        foreach (var message in messages)
            activities.Add((message.AuthorId, new InboxActivity(
                InboxActivityKind.Message, message.Kind, Summary(message.Author), message.Text, message.At)));

        var latest = activities.MaxBy(a => a.Activity.At).Activity;
        // What Taskel itself recorded (no author) counts as someone else's.
        var othersLast = activities.Where(a => a.AuthorId != userId).Select(a => (DateTime?)a.Activity.At).Max();
        var seen = read?.ReadAt ?? since;
        var unread = read?.MarkedUnread == true || (othersLast is { } last && last > seen);
        return new InboxStateResponse(unread, latest.At, latest, read?.ReadAt);
    }

    private static UserSummary? Summary(User? user) => user is null ? null : UserSummary.From(user);
}
