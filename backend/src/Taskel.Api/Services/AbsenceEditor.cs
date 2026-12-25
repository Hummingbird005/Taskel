using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// Setting and ending a leave, by the person or by their manager, handing over open tasks to the substitute, and the
/// summary on return. What happens to tasks given meanwhile is in <see cref="Absences"/>.
/// </summary>
public class AbsenceEditor(TaskelDbContext db, AbsenceNotifier notifier, PriorityLevels levels)
{
    /// <summary>A leave under way or coming; one that is over is as good as none.</summary>
    public static bool HasLeave(User user) => user.AwayUntil >= Absences.Today();

    /// <summary>
    /// Sets or changes a leave. What is wrong with the request goes to <paramref name="errors"/>, and then nothing changes.
    /// </summary>
    /// <param name="user">Whose leave it is, tracked, with their substitute.</param>
    /// <param name="by">Who sets it: the person, or a manager, and then it is recorded and the person is told.</param>
    public async Task SaveAsync(User user, SaveAbsenceRequest request, User by, ModelStateDictionary errors, CancellationToken ct)
    {
        var (from, until) = (request.From!.Value, request.Until!.Value);
        if (until < from)
            errors.AddModelError(nameof(request.Until), "The last day must not be before the first.");
        else if (until.DayNumber - from.DayNumber >= Absences.MaxDays)
            errors.AddModelError(nameof(request.Until), $"A leave can be at most {Absences.MaxDays} days long.");
        else if (until < Absences.Today())
            errors.AddModelError(nameof(request.Until), "The leave is already over.");
        else if (from.DayNumber - Absences.Today().DayNumber > Absences.MaxDays)
            errors.AddModelError(nameof(request.From), "The leave starts too far in the future.");
        User? substitute = null;
        if (request.SubstituteId is { } substituteId)
        {
            substitute = await db.Users.FirstOrDefaultAsync(u => u.Id == substituteId && u.LeftAt == null, ct);
            if (substitute is null) errors.AddModelError(nameof(request.SubstituteId), "The user does not exist.");
            else if (substituteId == user.Id) errors.AddModelError(nameof(request.SubstituteId), "Choose someone else as the substitute.");
        }
        if (!errors.IsValid) return;
        if (HasLeave(user) && (user.AwayFrom, user.AwayUntil, user.SubstituteId) == (from, until, substitute?.Id)) return;

        var manager = by.Id == user.Id ? null : by;
        var before = HasLeave(user) ? (Period: PeriodOf(user), Substitute: NameOf(user.Substitute)) : default;
        if (!HasLeave(user)) user.AwaySetAt = DateTime.UtcNow;
        user.AwayFrom = from;
        user.AwayUntil = until;
        user.SubstituteId = substitute?.Id;
        user.Substitute = substitute;
        if (manager is not null) Record(AuditActions.AbsenceSet, user, before.Period, PeriodOf(user), before.Substitute, NameOf(substitute));
        await db.SaveChangesAsync(ct);
        // A manager who is the substitute has just chosen themselves.
        if (substitute is not null && substitute.Id != by.Id) await notifier.ChosenAsync(user, substitute, manager);
        if (manager is not null) await notifier.ChangedByManagerAsync(user, manager, ended: false);
    }

    /// <summary>Ends the leave now, or gives up the one to come. The tasks the substitute got stay with them.</summary>
    public async Task EndAsync(User user, User by, CancellationToken ct)
    {
        if (!HasLeave(user)) return;
        var manager = by.Id == user.Id ? null : by;
        if (manager is not null) Record(AuditActions.AbsenceEnded, user, null, PeriodOf(user), null, NameOf(user.Substitute));
        user.AwayFrom = null;
        user.AwayUntil = null;
        user.SubstituteId = null;
        user.Substitute = null;
        await db.SaveChangesAsync(ct);
        if (manager is not null) await notifier.ChangedByManagerAsync(user, manager, ended: true);
    }

    /// <param name="own">For the person themselves: with the summary on return.</param>
    public async Task<AbsenceResponse> ToResponseAsync(User user, bool own, CancellationToken ct)
    {
        var today = Absences.Today();
        var replaced = await db.Users.AsNoTracking()
            .Where(u => u.SubstituteId == user.Id && u.LeftAt == null && u.AwayUntil >= today)
            .OrderBy(u => u.AwayFrom).ThenBy(u => u.Email)
            .ToListAsync(ct);
        var replacing = replaced.Select(u => new ReplacedPerson(UserSummary.From(u), u.AwayFrom!.Value, u.AwayUntil!.Value)).ToList();
        if (!HasLeave(user))
            return new AbsenceResponse(null, null, false, null, null, replacing, own ? await SummaryAsync(user, ct) : null);

        var (from, until) = (user.AwayFrom!.Value, user.AwayUntil!.Value);
        var substitute = user.Substitute;
        var both = substitute is { AwayFrom: { } theirFrom, AwayUntil: { } theirUntil }
                   && theirFrom <= until && theirUntil >= from && theirUntil >= today
            ? new AbsencePeriod(theirFrom, theirUntil)
            : null;
        return new AbsenceResponse(from, until, Absences.IsAway(user, today),
            substitute is null ? null : UserSummary.From(substitute), both, replacing);
    }

    /// <summary>The tasks that reached the substitute because of the last leave, open ones first.</summary>
    private async Task<IReadOnlyList<ReturnedTask>?> SummaryAsync(User user, CancellationToken ct)
    {
        if (user.AwaySetAt is not { } since) return null;
        var steps = await db.TaskForwards.AsNoTracking()
            .Where(f => f.FromUserId == user.Id && f.OnLeave && f.At >= since
                        // Not what they can no longer open, after a move to another department.
                        && !db.TaskRevocations.Any(r => r.UserId == user.Id && r.TaskId == f.TaskId))
            .OrderBy(f => f.At).ToListAsync(ct);
        if (steps.Count == 0) return null;
        var ids = steps.Select(s => s.TaskId).Distinct().ToList();
        var tasks = await db.Tasks.AsNoTracking().Include(t => t.Assignee).Include(t => t.Owner).Include(t => t.Group)
            .Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        return tasks
            .OrderBy(t => t.IsCompleted).ThenBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.CreatedAt)
            .Select(t => new ReturnedTask(t.Id, t.Title, t.DueDate, steps.Last(s => s.TaskId == t.Id).HandedOver,
                t.Assignee is { } a ? UserSummary.From(a) : t.GroupId is null ? UserSummary.From(t.Owner!) : null,
                t.AssigneeId is null ? t.Group?.Name : null, t.IsCompleted, t.CompletedAt))
            .ToList();
    }

    public async Task<HandoverResponse> HandoverAsync(User user, CancellationToken ct)
    {
        if (Receiver(user) is not { } substitute) return new HandoverResponse(null, []);
        var tasks = await HeldBy(user.Id).AsNoTracking().Include(t => t.Project).ToListAsync(ct);
        var blocked = await BlockedAsync(tasks, substitute.Id, ct);
        return new HandoverResponse(UserSummary.From(substitute), tasks
            .OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.PriorityLevel ?? int.MaxValue).ThenBy(t => t.CreatedAt)
            .Select(t => new HandoverTask(t.Id, t.Title, t.DueDate, t.Priority, t.Project?.Name, t.UserId == user.Id,
                blocked.TryGetValue(t.Id, out var why) ? why : null))
            .ToList());
    }

    /// <summary>
    /// Gives the tasks to the substitute, each with a step in its history. False, and nothing is changed, when one is no
    /// longer the person's, or cannot go to the substitute.
    /// </summary>
    public async Task<bool> HandOverAsync(User user, IReadOnlyList<Guid> taskIds, CancellationToken ct)
    {
        if (Receiver(user) is not { } substitute) return false;
        var ids = taskIds.Distinct().ToList();
        await db.LockTasksAsync(ids, ct);
        var tasks = await HeldBy(user.Id).Include(t => t.Forwards).Where(t => ids.Contains(t.Id))
            // By level within a day: making room for one must not push another onto a level given a moment ago.
            .OrderBy(t => t.DueDate).ThenBy(t => t.PriorityLevel).ThenBy(t => t.CreatedAt).ToListAsync(ct);
        if (tasks.Count != ids.Count || (await BlockedAsync(tasks, substitute.Id, ct)).Count > 0) return false;

        foreach (var task in tasks)
        {
            Absences.PassOn(task, user, substitute, user.Id);
            await levels.FitOrDropAsync(task, ct);
        }
        await db.SaveChangesAsync(ct);
        await notifier.HandedOverAsync(user, substitute, tasks.Select(t => t.Title).ToList());
        return true;
    }

    /// <summary>Who can take over the person's tasks now: the substitute of their leave, unless away or gone.</summary>
    private static User? Receiver(User user) =>
        HasLeave(user) && user.Substitute is { LeftAt: null } substitute && !Absences.IsAway(substitute, Absences.Today()) ? substitute : null;

    /// <summary>The open tasks someone works on: theirs with nobody else, or assigned to them; not those waiting for a manager.</summary>
    private IQueryable<TaskItem> HeldBy(Guid userId) =>
        db.Tasks.Where(t => !t.IsCompleted && t.ReassignFromId == null
                            && (t.AssigneeId == userId || (t.AssigneeId == null && t.GroupId == null && t.UserId == userId)));

    private async Task<Dictionary<Guid, HandoverBlocked>> BlockedAsync(List<TaskItem> tasks, Guid substituteId, CancellationToken ct)
    {
        var ids = tasks.Select(t => t.Id).ToList();
        var waiting = await db.Tasks.Where(t => !t.IsCompleted && t.ParentTaskId != null && ids.Contains(t.ParentTaskId.Value))
            .Select(t => t.ParentTaskId!.Value).Distinct().ToListAsync(ct);
        var theirs = (await ProjectPeople.ProjectsOf(db, substituteId).ToListAsync(ct)).ToHashSet();
        var blocked = waiting.ToDictionary(id => id, _ => HandoverBlocked.WaitingForAnswers);
        foreach (var task in tasks.Where(t => t.ProjectId is { } project && !theirs.Contains(project)))
            blocked[task.Id] = HandoverBlocked.OutsideProject;
        return blocked;
    }

    private void Record(string action, User person, string? oldPeriod, string? period, string? oldSubstitute, string? substitute)
    {
        var changes = new List<AuditChange> { new("leave", oldPeriod == period ? null : oldPeriod, period) };
        if (oldSubstitute != substitute) changes.Add(new AuditChange("substitute", oldSubstitute, substitute));
        else if (substitute is not null) changes.Add(new AuditChange("substitute", To: substitute));
        db.Audit.Add(action, targetType: AuditTargets.Account, targetId: person.Id, targetName: AuditTrail.NameOf(person), changes: changes);
    }

    private static string? NameOf(User? user) => user is null ? null : AuditTrail.NameOf(user);

    private static string? PeriodOf(User user) =>
        user is { AwayFrom: { } from, AwayUntil: { } until } ? AbsenceNotifier.Period(from, until) : null;
}
