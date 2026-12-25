using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;
using Taskel.Api.Validation;

namespace Taskel.Api.Controllers;

/// <summary>
/// The open tasks left behind by people who moved or left (<b>De realocat</b>): those they held, to give to someone, and
/// those they created, to give a new creator. A manager has their department's (<see cref="ReassignmentController"/>);
/// administrators have everyone's (<see cref="AdminReassignmentController"/>).
/// </summary>
[ApiController]
[Authorize]
public abstract class WaitingTasksController(
    TaskelDbContext db, TaskNotifier notifier, PriorityLevels levels, ProjectPeople projects, Absences absences, ILogger logger)
    : DepartmentController
{
    protected TaskelDbContext Db { get; } = db;
    protected TaskNotifier Notifier { get; } = notifier;
    protected PriorityLevels Levels { get; } = levels;
    protected Absences Absences { get; } = absences;

    /// <summary>Whether the caller has every department's list and may give the tasks to anyone.</summary>
    protected abstract bool Everywhere { get; }

    /// <summary>Who is asking, or why they may not.</summary>
    protected abstract Task<(ActionResult? Error, User? Caller)> CallerAsync(CancellationToken ct);

    /// <summary>The department whose list is asked for (null: none), or why the caller may not see it.</summary>
    protected abstract Task<(ActionResult? Error, string? Department)> ListToShowAsync(string? department, CancellationToken ct);

    /// <summary>The validation error listing the ids of the tasks whose project the chosen person is not in.</summary>
    private const string OutsideProjectField = "OutsideProject";

    /// <summary>
    /// The department's <b>De realocat</b> list: the open tasks people held when they moved to another department,
    /// oldest first. Nobody works on them until a manager gives them to someone (<see cref="Reassign"/>).
    /// </summary>
    /// <param name="department">
    /// The department to show. Managers may only name their own; for administrators, none means the tasks of people who
    /// had no department.
    /// </param>
    [HttpGet("reassign")]
    public async Task<ActionResult<IEnumerable<ReassignEntry>>> GetToReassign(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        CancellationToken ct)
    {
        var (error, shown) = await ListToShowAsync(department, ct);
        if (error is not null) return error;
        if (shown is null && !Everywhere) return Ok(Array.Empty<ReassignEntry>());
        var waiting = shown is null ? Db.Tasks.WaitingWithoutDepartment() : Db.Tasks.WaitingIn(shown);

        var ids = await waiting.Select(t => t.Id).ToListAsync(ct);
        var tasks = await TeamTasks.WithDetails(Db.Tasks.AsNoTracking().Include(t => t.ReassignFrom))
            .Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.ReassignSince).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.CreatedAt)
            .ToListAsync(ct);
        return Ok(tasks.Select(t => new ReassignEntry(
            TaskResponse.From(t, TaskAccess.Viewer), UserSummary.From(t.ReassignFrom!),
            t.ReassignFrom!.LeftAt is null ? t.ReassignFrom.Department : null, t.ReassignSince!.Value)));
    }

    /// <summary>
    /// Gives tasks from the <b>De realocat</b> list to one person of the department (an administrator: anyone), or back
    /// to the group each was taken from. A task that was the leaver's own becomes the new person's: they are its creator
    /// too, and so of the copies distributed from it. Each task's history records who gave it, from whom and to whom;
    /// the people are told by email. All or nothing: a task no longer waiting, or of another department, stops the
    /// whole request.
    /// </summary>
    [HttpPost("reassign")]
    [Atomic]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> Reassign(ReassignRequest request, CancellationToken ct)
    {
        var (refused, caller) = await CallerAsync(ct);
        if (refused is not null) return refused;
        var user = caller!;

        var ids = request.TaskIds.Distinct().ToList();
        await Db.LockTasksAsync(ids, ct);
        var tasks = await TeamTasks.WithDetails(Db.Tasks.Include(t => t.ReassignFrom)).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (!Everywhere && tasks.Any(t => !TeamTasks.SameDepartment(t.Department, user.Department))) return OtherDepartment();
        if (tasks.Any(t => t.ReassignFromId is null || t.IsCompleted))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks are no longer waiting to be reassigned: reload the list.");
        // All from one department, or all from people who had none.
        if (tasks.Select(t => t.Department?.Trim().ToLowerInvariant()).Distinct().Count() > 1)
        {
            ModelState.AddModelError(nameof(request.TaskIds), "Choose tasks of one department.");
            return ValidationProblem(ModelState);
        }

        User? assignee = null;
        if (request.ToGroup)
        {
            if (tasks.Any(t => t.GroupId is null))
            {
                ModelState.AddModelError(nameof(request.ToGroup), "Only tasks taken from a group can go back to it.");
                return ValidationProblem(ModelState);
            }
        }
        else
        {
            assignee = await Db.Users.FirstOrDefaultAsync(u => u.Id == request.AssigneeId && u.LeftAt == null, ct);
            if (assignee is null)
            {
                ModelState.AddModelError(nameof(request.AssigneeId), "The user does not exist.");
                return ValidationProblem(ModelState);
            }
            // A manager gives work within the department: to someone in it, as it is now.
            if (!Everywhere && !TeamTasks.SameDepartment(assignee.Department, user.Department))
            {
                ModelState.AddModelError(nameof(request.AssigneeId), "Choose someone in the tasks' department.");
                return ValidationProblem(ModelState);
            }
            if (await AddOutsideProjectErrorAsync(tasks, assignee.Id, nameof(request.AssigneeId), ct))
            {
                return ValidationProblem(ModelState);
            }
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var now = DateTime.UtcNow;
        var creatorsGone = await CreatorsGoneAsync(tasks, ct);
        var leavers = tasks.Select(t => AuditTrail.NameOf(t.ReassignFrom!)).ToList();
        var copiesOf = new List<(Guid ParentId, Guid OldOwner, Guid NewOwner)>();
        var onLeave = new Dictionary<Guid, User>();
        foreach (var task in tasks)
        {
            var from = task.ReassignFrom!;
            var fromName = from.DisplayName ?? from.Email;
            var why = WhyGone(from, task);
            string text;
            if (assignee is null)
            {
                task.AssigneeId = null;
                text = $"De la {fromName}, {why}, înapoi în grupul {task.Group?.Name}";
            }
            else if (task.UserId == from.Id)
            {
                // Their own task: the new person takes it over entirely, the answers to it included.
                copiesOf.Add((task.Id, task.UserId, assignee.Id));
                task.UserId = assignee.Id;
                task.AssigneeId = null;
                task.GroupId = null;
                text = $"De la {fromName}, {why}, la {assignee.DisplayName ?? assignee.Email}, care devine și creatorul lui";
            }
            else
            {
                // Back with whoever created it, it is simply theirs.
                task.AssigneeId = assignee.Id == task.UserId ? null : assignee.Id;
                task.GroupId = null;
                text = $"De la {fromName}, {why}, la {assignee.DisplayName ?? assignee.Email}";
            }
            // A reason the previous holder wrote is theirs; a distributed task still waits for its answers.
            if (task.WaitingReason?.StartsWith(Distributions.WaitingPrefix, StringComparison.Ordinal) != true)
            {
                task.WaitingReason = null;
                task.WaitingSince = null;
            }
            task.ReassignFromId = null;
            task.ReassignSince = null;
            TaskResponse.MarkTakenOver(task, from.Id, now, TakeoverKind.Reassigned);
            // Back in a group, a task the leaver created has nobody to answer to: it waits for a new creator. So does
            // one whose creator had already gone.
            if ((assignee is null && task.UserId == from.Id) || creatorsGone.Contains(task.Id))
            {
                task.OrphanedSince ??= now;
                task.OrphanedDepartment ??= task.Department;
            }
            Db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Reassigned,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
            if (assignee is not null && await Absences.RedirectAsync(task, user.Id, ct) is { } away) onLeave[task.Id] = away;
            await Levels.FitOrDropAsync(task, ct);
        }
        RecordReassigned(AuditActions.TasksReassigned, assignee, tasks.Count, tasks[0].Department,
            leavers, assignee is null ? tasks.Select(t => t.Group!.Name) : []);
        await Db.SaveChangesAsync(ct);
        // Given back to someone who had lost them with a move: they see them again (also as their creator).
        if (assignee is not null)
            await Db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == assignee.Id).ExecuteDeleteAsync(ct);
        // The copies distributed from a task that changed hands answer to its new holder.
        foreach (var (parentId, oldOwner, newOwner) in copiesOf)
            await GiveCreatorAsync(Db.Tasks.Where(t => t.ParentTaskId == parentId && t.UserId == oldOwner && !t.IsCompleted), newOwner, user.Id, null, ct);
        logger.LogInformation("{Manager} reassigned {Count} tasks to {Assignee}", user.Id, tasks.Count, assignee?.Id.ToString() ?? "their groups");

        foreach (var task in tasks)
        {
            await Db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
            await Notifier.TaskReceivedAsync(task, user.Id, TaskNotificationReason.Reassigned, note, onLeave.GetValueOrDefault(task.Id), ct);
        }
        return Ok(tasks.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>
    /// The department's tasks waiting for a new creator: their creator moved or left while someone else held them, so
    /// the answer, when they are completed, would reach nobody. Oldest first.
    /// </summary>
    [HttpGet("reassign/creators")]
    public async Task<ActionResult<IEnumerable<CreatorEntry>>> GetCreatorsToChoose(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        CancellationToken ct)
    {
        var (error, shown) = await ListToShowAsync(department, ct);
        if (error is not null) return error;
        if (shown is null && !Everywhere) return Ok(Array.Empty<CreatorEntry>());
        var waiting = shown is null ? Db.Tasks.OrphanedWithoutDepartment() : Db.Tasks.OrphanedIn(shown);

        var ids = await waiting.Select(t => t.Id).ToListAsync(ct);
        var tasks = await TeamTasks.WithDetails(Db.Tasks.AsNoTracking())
            .Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.OrphanedSince).ThenBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenBy(t => t.CreatedAt)
            .ToListAsync(ct);
        return Ok(tasks.Select(t => new CreatorEntry(
            TaskResponse.From(t, TaskAccess.Viewer), UserSummary.From(t.Owner!),
            t.Owner!.LeftAt is null ? t.Owner.Department : null, t.OrphanedSince!.Value)));
    }

    /// <summary>
    /// Makes someone of the department (an administrator: anyone) the creator of tasks waiting for one: they see the
    /// task and get the answer when it is completed. The task's history records it; they are told by email.
    /// </summary>
    [HttpPost("reassign/creator")]
    [Atomic]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> ChooseCreator(CreatorRequest request, CancellationToken ct)
    {
        var (refused, caller) = await CallerAsync(ct);
        if (refused is not null) return refused;
        var user = caller!;

        var ids = request.TaskIds.Distinct().ToList();
        await Db.LockTasksAsync(ids, ct);
        var tasks = await Db.Tasks.Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (tasks.Any(t => t.OrphanedSince is null || t.IsCompleted))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks no longer wait for a new creator: reload the list.");
        if (!Everywhere && tasks.Any(t => !TeamTasks.SameDepartment(t.OrphanedDepartment, user.Department))) return OtherDepartment();

        var creator = await Db.Users.FirstOrDefaultAsync(u => u.Id == request.CreatorId && u.LeftAt == null, ct);
        if (creator is null)
        {
            ModelState.AddModelError(nameof(request.CreatorId), "The user does not exist.");
            return ValidationProblem(ModelState);
        }
        if (tasks.Select(t => t.OrphanedDepartment?.Trim().ToLowerInvariant()).Distinct().Count() > 1
            || (!Everywhere && !TeamTasks.SameDepartment(creator.Department, user.Department)))
        {
            ModelState.AddModelError(nameof(request.CreatorId), "Choose someone in the tasks' department.");
            return ValidationProblem(ModelState);
        }
        if (await AddOutsideProjectErrorAsync(tasks, creator.Id, nameof(request.CreatorId), ct))
        {
            return ValidationProblem(ModelState);
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var owners = tasks.Select(t => t.UserId).Distinct().ToList();
        var before = await Db.Users.AsNoTracking().Where(u => owners.Contains(u.Id)).ToListAsync(ct);
        // Saved with the change, by GiveCreatorAsync.
        RecordReassigned(AuditActions.TaskCreatorChanged, creator, tasks.Count, tasks[0].OrphanedDepartment, before.Select(AuditTrail.NameOf), []);
        await GiveCreatorAsync(Db.Tasks.Where(t => ids.Contains(t.Id)), creator.Id, user.Id, note, ct);
        logger.LogInformation("{Manager} made {Creator} the creator of {Count} tasks", user.Id, creator.Id, ids.Count);

        var given = await TeamTasks.WithDetails(Db.Tasks.AsNoTracking()).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        foreach (var task in given)
            await Notifier.TellAsync(task, creator.Id, user.Id, TaskNotificationReason.CreatorChanged, note, ct);
        return Ok(given.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>One entry for the whole request: how many tasks, from whom and to whom. Each task's own history has the rest.</summary>
    protected void RecordReassigned(string action, User? to, int count, string? department, IEnumerable<string> from, IEnumerable<string> groups) =>
        Db.Audit.Add(action, targetType: to is null ? AuditTargets.Task : AuditTargets.Account, targetId: to?.Id,
            targetName: to is null ? null : AuditTrail.NameOf(to),
            changes: new[]
            {
                new AuditChange("tasks", To: count.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new AuditChange("takenFrom", To: AuditTrail.List(from)),
                new AuditChange("toGroup", To: AuditTrail.List(groups)),
                new AuditChange("department", To: department)
            }.Where(c => c.To is not null).ToList());

    /// <summary>Makes <paramref name="creatorId"/> the creator of the tasks, with a step in each one's history.</summary>
    private async Task GiveCreatorAsync(IQueryable<TaskItem> which, Guid creatorId, Guid byId, string? note, CancellationToken ct)
    {
        var tasks = await which.Include(t => t.Owner).ToListAsync(ct);
        if (tasks.Count == 0) return;
        var creator = await Db.Users.AsNoTracking().FirstAsync(u => u.Id == creatorId, ct);
        var creatorName = creator.DisplayName ?? creator.Email;
        foreach (var task in tasks)
        {
            var before = task.Owner!;
            var why = before.LeftAt is null ? "care s-a mutat în alt departament" : "care a plecat din organizație";
            var text = $"Creator nou: {creatorName}, în locul lui {before.DisplayName ?? before.Email}, {why}";
            task.UserId = creatorId;
            task.OrphanedSince = null;
            task.OrphanedDepartment = null;
            Db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = byId, Kind = TaskMessageKind.CreatorChanged,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
        }
        await Db.SaveChangesAsync(ct);
        var ids = tasks.Select(t => t.Id).ToList();
        await Db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == creatorId).ExecuteDeleteAsync(ct);
    }

    /// <summary>The tasks among these whose creator lost them with a move (other than the one who held them).</summary>
    private async Task<HashSet<Guid>> CreatorsGoneAsync(List<TaskItem> tasks, CancellationToken ct)
    {
        var ids = tasks.Where(t => t.UserId != t.ReassignFromId).Select(t => t.Id).ToList();
        if (ids.Count == 0) return [];
        return (await Db.TaskRevocations
                .Where(r => ids.Contains(r.TaskId) && Db.Tasks.Any(t => t.Id == r.TaskId && t.UserId == r.UserId))
                .Select(r => r.TaskId)
                .ToListAsync(ct))
            .ToHashSet();
    }

    /// <summary>
    /// Why the task waits, in words: the person who held it left the organization, moved to another department, or,
    /// still in the task's department, was taken out of the task's project.
    /// </summary>
    private static string WhyGone(User from, TaskItem task)
    {
        if (from.LeftAt is not null) return "care a plecat din organizație";
        if (task.Project is { } project && TeamTasks.SameDepartment(from.Department, task.Department))
            return $"care a ieșit din proiectul {project.Name}";
        return "care s-a mutat în alt departament";
    }

    /// <summary>
    /// Refuses, in the model state, to give someone tasks of projects they are not in; false when there are none. The
    /// ids of those tasks go under <see cref="OutsideProjectField"/>, so the page can name them.
    /// </summary>
    protected async Task<bool> AddOutsideProjectErrorAsync(IReadOnlyCollection<TaskItem> tasks, Guid userId, string field, CancellationToken ct)
    {
        var outside = new List<Guid>();
        foreach (var project in tasks.Where(t => t.ProjectId is not null).GroupBy(t => t.ProjectId!.Value))
        {
            if (!await projects.IsPersonAsync(project.Key, userId, ct)) outside.AddRange(project.Select(t => t.Id));
        }
        if (outside.Count == 0) return false;

        ModelState.AddModelError(field, "Some of these tasks are in a project this person is not in: add them to the project first.");
        foreach (var id in outside) ModelState.AddModelError(OutsideProjectField, id.ToString());
        return true;
    }
}
