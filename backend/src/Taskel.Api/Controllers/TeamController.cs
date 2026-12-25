using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Attachments;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;
using Taskel.Api.Validation;

namespace Taskel.Api.Controllers;

/// <summary>
/// A department's workload, for its manager. A manager sees the people who share their department;
/// an administrator may look at any department. A person's tasks are the ones they are responsible
/// for: assigned to them, or created by them and not handed to someone else or to a group.
/// </summary>
[ApiController]
[Authorize]
[Route("api/team")]
public class TeamController(
    TaskelDbContext db, CurrentUser currentUser, AttachmentStore attachments, TaskNotifier notifier, PriorityLevels levels,
    ProjectPeople projects, Absences absences, AbsenceEditor absenceEditor,
    ReassignNotifier reassignNotifier, ILogger<TeamController> logger)
    : ControllerBase
{
    /// <summary>How long a completed task stays in the team's list.</summary>
    private static readonly TimeSpan RecentlyCompleted = TimeSpan.FromDays(14);

    /// <summary>The validation error listing the ids of the tasks whose project the chosen person is not in.</summary>
    private const string OutsideProjectField = "OutsideProject";

    /// <summary>The validation error listing the ids of the tasks that must stay where they are until colleagues answer.</summary>
    private const string WaitingForAnswersField = "WaitingForAnswers";

    /// <summary>
    /// Every task the people of a department are responsible for: the open ones, and those completed in the last
    /// two weeks. For reading, and for moving tasks (<see cref="Reschedule"/>).
    /// </summary>
    /// <param name="department">The department to show. Managers may only name their own.</param>
    [HttpGet("tasks")]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> GetTeamTasks(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;
        if (requested is null) return Ok(Array.Empty<TaskResponse>());

        // The ids first, then the details by id: the split queries of the details would each repeat the union.
        var ids = await OpenOrCompletedSince(requested, DateTime.UtcNow - RecentlyCompleted).Select(t => t.Id).ToListAsync(ct);
        var tasks = await WithDetails(db.Tasks.AsNoTracking())
            .Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(ct);
        return Ok(tasks.Select(task => TaskResponse.From(task, TaskAccess.Viewer)));
    }

    /// <summary>
    /// Moves a task someone in the manager's department is responsible for (an administrator: anyone) to another day,
    /// another level within its day, or both. A taken level pushes the person's other tasks on that day down. The
    /// reason is required: it is kept in the task's history, with what changed, and the person responsible is told.
    /// </summary>
    [HttpPut("tasks/{taskId:guid}/schedule")]
    [Atomic(Task = "taskId")]
    public async Task<ActionResult<TaskResponse>> Reschedule(Guid taskId, RescheduleTaskRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var task = await WithDetails(db.Tasks).FirstOrDefaultAsync(t => t.Id == taskId, ct);
        // A task waiting for a group is nobody's yet: it has no one to manage.
        var responsibleId = task?.AssigneeId ?? (task is { GroupId: null } ? task.UserId : null);
        if (task is null || responsibleId is null) return NotFound();
        var responsible = await db.Users.AsNoTracking().FirstAsync(u => u.Id == responsibleId, ct);
        if (role != UserRole.Admin && !SameDepartment(task.Department, user.Department)) return OtherDepartment();
        if (task.IsCompleted)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "This task is completed; it can no longer be moved.");
        if (request.DueDate is { } due && task.StartDate is { } start && start > due)
        {
            ModelState.AddModelError(nameof(request.DueDate), $"The due date cannot be before the task's start date ({start:yyyy-MM-dd}).");
            return ValidationProblem(ModelState);
        }
        if (request.DueDate == task.DueDate && request.PriorityLevel == task.PriorityLevel)
            return Ok(TaskResponse.From(task, TaskAccess.Viewer));

        var (oldDue, oldLevel) = (task.DueDate, task.PriorityLevel);
        task.DueDate = request.DueDate;
        task.PriorityLevel = request.PriorityLevel;
        var pushed = new List<TaskItem>();
        if (await levels.MakeRoomAsync(task, ct, pushed) is { } full)
        {
            (task.DueDate, task.PriorityLevel) = (oldDue, oldLevel);
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: $"Priority levels {request.PriorityLevel} to {PriorityLevels.Max} are all taken on {full:yyyy-MM-dd}: choose another level.");
        }

        var lines = new List<string>();
        if (oldDue != task.DueDate) lines.Add($"Termen: {DateText(oldDue)} → {DateText(task.DueDate)}");
        if (oldLevel != task.PriorityLevel) lines.Add($"Nivel: {LevelText(oldLevel)} → {LevelText(task.PriorityLevel)}");
        if (pushed.Count > 0)
            lines.Add("Coborâte cu un nivel: " + string.Join(", ", pushed.Select(t => $"„{t.Title}”")));
        lines.Add($"Motiv: {request.Reason.Trim()}");
        var details = string.Join("\n", lines);

        db.TaskMessages.Add(new TaskMessage { TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Rescheduled, Text = details });
        await db.SaveChangesAsync(ct);
        await notifier.TellAsync(task, responsible.Id, user.Id, TaskNotificationReason.Rescheduled, details, ct);
        return Ok(TaskResponse.From(task, TaskAccess.Viewer));
    }

    /// <summary>
    /// Takes open tasks from the people of the manager's department who hold them (an administrator: from anyone) and
    /// gives them to a colleague, whether or not anyone is on leave. Their creators stay the same. Each task's history
    /// records the step; whoever had them and whoever gets them are told by email. All or nothing.
    /// </summary>
    [HttpPost("tasks/reassign")]
    [Atomic]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> ReassignHeld(ReassignHeldRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var ids = request.TaskIds.Distinct().ToList();
        await db.LockTasksAsync(ids, ct);
        var tasks = await WithDetails(db.Tasks).Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.DueDate).ThenBy(t => t.PriorityLevel).ThenBy(t => t.CreatedAt).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (role != UserRole.Admin && tasks.Any(t => !SameDepartment(t.Department, user.Department))) return OtherDepartment();
        // Completed, waiting in De realocat, or waiting for someone in a group to take it: nobody holds it.
        if (tasks.Any(t => t.IsCompleted || t.ReassignFromId is not null || (t.AssigneeId is null && t.GroupId is not null)))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks are no longer with anyone: reload the list.");

        var assignee = await db.Users.FirstOrDefaultAsync(u => u.Id == request.AssigneeId && u.LeftAt == null, ct);
        if (assignee is null)
            ModelState.AddModelError(nameof(request.AssigneeId), "The user does not exist.");
        else if (role != UserRole.Admin && !SameDepartment(assignee.Department, user.Department))
            ModelState.AddModelError(nameof(request.AssigneeId), "Choose someone in the tasks' department.");
        else if (tasks.Any(t => HolderOf(t).Id == assignee.Id))
            ModelState.AddModelError(nameof(request.AssigneeId), "Some of these tasks are already with this person.");
        else if (tasks.Any(t => t.ParentTaskId is not null && t.UserId == assignee.Id))
            ModelState.AddModelError(nameof(request.AssigneeId), "This person distributed some of these tasks and waits for their answers.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var waiting = await db.Tasks.Where(t => !t.IsCompleted && t.ParentTaskId != null && ids.Contains(t.ParentTaskId.Value))
            .Select(t => t.ParentTaskId!.Value).Distinct().ToListAsync(ct);
        foreach (var id in waiting) ModelState.AddModelError(WaitingForAnswersField, id.ToString());
        await AddOutsideProjectErrorAsync(tasks, assignee!.Id, nameof(request.AssigneeId), ct);
        // To someone on leave whose substitute is the one who has it: it would come straight back.
        foreach (var projectId in tasks.Select(t => t.ProjectId).Distinct())
        {
            if (await absences.OutcomeAsync(assignee.Id, user.Id, projectId, ct) is { GoesTo: { } substitute }
                && tasks.Any(t => t.ProjectId == projectId && HolderOf(t).Id == substitute.Id))
            {
                ModelState.AddModelError(nameof(request.AssigneeId), "This person is on leave, and their substitute already has some of these tasks.");
                break;
            }
        }
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var now = DateTime.UtcNow;
        var moved = new List<(TaskItem Task, User From, User? OnLeave)>();
        // Saved one by one, so that each finds the levels of those before it, whoever they come from; all or nothing.
        foreach (var task in tasks)
        {
            var from = HolderOf(task);
            task.AssigneeId = assignee.Id == task.UserId ? null : assignee.Id;
            task.GroupId = null;
            // The reason was the previous holder's.
            task.WaitingReason = null;
            task.WaitingSince = null;
            // Whoever asked for it back has it now.
            foreach (var forward in task.Forwards.Where(f => f.FromUserId == assignee.Id)) forward.ReturnPending = false;
            TaskResponse.MarkTakenOver(task, from.Id, now, TakeoverKind.ByManager);
            var text = $"De la {ProjectNotifier.NameOf(from)} la {ProjectNotifier.NameOf(assignee)}";
            db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Reassigned,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
            moved.Add((task, from, await absences.RedirectAsync(task, user.Id, ct)));
            await levels.FitOrDropAsync(task, ct);
            await db.SaveChangesAsync(ct);
        }
        RecordReassigned(AuditActions.TasksReassigned, assignee, tasks.Count, tasks[0].Department, moved.Select(m => AuditTrail.NameOf(m.From)), []);
        await db.SaveChangesAsync(ct);
        // Given to someone who had lost them with a move: they see them again.
        await db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == assignee.Id).ExecuteDeleteAsync(ct);
        logger.LogInformation("{Manager} took {Count} tasks from their holders and gave them to {Assignee}", user.Id, tasks.Count, assignee.Id);

        foreach (var task in tasks) await db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
        foreach (var part in moved.GroupBy(m => HolderOf(m.Task)))
        {
            var given = part.ToList();
            if (given.Count == 1)
                await notifier.TaskReceivedAsync(given[0].Task, user.Id, TaskNotificationReason.TakenFromColleague, note, given[0].OnLeave, ct);
            else await reassignNotifier.GivenAsync(part.Key, user, given.Select(m => m.Task.Title).ToList(), note, given[0].OnLeave);
        }
        foreach (var part in moved.GroupBy(m => m.From))
            await reassignNotifier.TakenAsync(part.Key, user, part.Select(m => (m.Task.Title, ProjectNotifier.NameOf(HolderOf(m.Task)))).ToList(),
                note, someTheirs: part.Any(m => m.Task.UserId == part.Key.Id));
        return Ok(tasks.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>Who has a task that is with someone: its assignee, or its creator. Needs its people loaded.</summary>
    private static User HolderOf(TaskItem task) => task.Assignee ?? task.Owner!;

    /// <summary>
    /// The department's <b>De realocat</b> list: the open tasks people held when they moved to another department,
    /// oldest first. Nobody works on them until a manager gives them to someone (<see cref="Reassign"/>).
    /// </summary>
    /// <param name="department">The department to show. Managers may only name their own.</param>
    [HttpGet("reassign")]
    /// <param name="withoutDepartment">Administrators only: the tasks of people who had no department.</param>
    public async Task<ActionResult<IEnumerable<ReassignEntry>>> GetToReassign(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] bool withoutDepartment,
        CancellationToken ct)
    {
        IQueryable<TaskItem> waiting;
        if (withoutDepartment)
        {
            var me = await currentUser.GetAsync(User, ct);
            if (me is null) return Unauthorized();
            if (me.Value.Role != UserRole.Admin) return OtherDepartment();
            waiting = WaitingWithoutDepartment();
        }
        else
        {
            var (error, shown) = await DepartmentToShowAsync(department, ct);
            if (error is not null) return error;
            if (shown is null) return Ok(Array.Empty<ReassignEntry>());
            waiting = WaitingIn(shown);
        }

        var ids = await waiting.Select(t => t.Id).ToListAsync(ct);
        var tasks = await WithDetails(db.Tasks.AsNoTracking().Include(t => t.ReassignFrom))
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
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var ids = request.TaskIds.Distinct().ToList();
        await db.LockTasksAsync(ids, ct);
        var tasks = await WithDetails(db.Tasks.Include(t => t.ReassignFrom)).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (role != UserRole.Admin && tasks.Any(t => !SameDepartment(t.Department, user.Department))) return OtherDepartment();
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
            assignee = await db.Users.FirstOrDefaultAsync(u => u.Id == request.AssigneeId && u.LeftAt == null, ct);
            if (assignee is null)
            {
                ModelState.AddModelError(nameof(request.AssigneeId), "The user does not exist.");
                return ValidationProblem(ModelState);
            }
            // A manager gives work within the department: to someone in it, as it is now.
            if (role != UserRole.Admin && !SameDepartment(assignee.Department, user.Department))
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
            db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Reassigned,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
            if (assignee is not null && await absences.RedirectAsync(task, user.Id, ct) is { } away) onLeave[task.Id] = away;
            await levels.FitOrDropAsync(task, ct);
        }
        RecordReassigned(AuditActions.TasksReassigned, assignee, tasks.Count, tasks[0].Department,
            leavers, assignee is null ? tasks.Select(t => t.Group!.Name) : []);
        await db.SaveChangesAsync(ct);
        // Given back to someone who had lost them with a move: they see them again (also as their creator).
        if (assignee is not null)
            await db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == assignee.Id).ExecuteDeleteAsync(ct);
        // The copies distributed from a task that changed hands answer to its new holder.
        foreach (var (parentId, oldOwner, newOwner) in copiesOf)
            await GiveCreatorAsync(db.Tasks.Where(t => t.ParentTaskId == parentId && t.UserId == oldOwner && !t.IsCompleted), newOwner, user.Id, null, ct);
        logger.LogInformation("{Manager} reassigned {Count} tasks to {Assignee}", user.Id, tasks.Count, assignee?.Id.ToString() ?? "their groups");

        foreach (var task in tasks)
        {
            await db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
            await notifier.TaskReceivedAsync(task, user.Id, TaskNotificationReason.Reassigned, note, onLeave.GetValueOrDefault(task.Id), ct);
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
        [FromQuery] bool withoutDepartment,
        CancellationToken ct)
    {
        IQueryable<TaskItem> waiting;
        if (withoutDepartment)
        {
            var me = await currentUser.GetAsync(User, ct);
            if (me is null) return Unauthorized();
            if (me.Value.Role != UserRole.Admin) return OtherDepartment();
            waiting = OrphanedWithoutDepartment();
        }
        else
        {
            var (error, shown) = await DepartmentToShowAsync(department, ct);
            if (error is not null) return error;
            if (shown is null) return Ok(Array.Empty<CreatorEntry>());
            waiting = OrphanedIn(shown);
        }

        var ids = await waiting.Select(t => t.Id).ToListAsync(ct);
        var tasks = await WithDetails(db.Tasks.AsNoTracking())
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
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var ids = request.TaskIds.Distinct().ToList();
        await db.LockTasksAsync(ids, ct);
        var tasks = await db.Tasks.Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (tasks.Any(t => t.OrphanedSince is null || t.IsCompleted))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks no longer wait for a new creator: reload the list.");
        if (role != UserRole.Admin && tasks.Any(t => !SameDepartment(t.OrphanedDepartment, user.Department))) return OtherDepartment();

        var creator = await db.Users.FirstOrDefaultAsync(u => u.Id == request.CreatorId && u.LeftAt == null, ct);
        if (creator is null)
        {
            ModelState.AddModelError(nameof(request.CreatorId), "The user does not exist.");
            return ValidationProblem(ModelState);
        }
        if (tasks.Select(t => t.OrphanedDepartment?.Trim().ToLowerInvariant()).Distinct().Count() > 1
            || (role != UserRole.Admin && !SameDepartment(creator.Department, user.Department)))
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
        var before = await db.Users.AsNoTracking().Where(u => owners.Contains(u.Id)).ToListAsync(ct);
        // Saved with the change, by GiveCreatorAsync.
        RecordReassigned(AuditActions.TaskCreatorChanged, creator, tasks.Count, tasks[0].OrphanedDepartment, before.Select(AuditTrail.NameOf), []);
        await GiveCreatorAsync(db.Tasks.Where(t => ids.Contains(t.Id)), creator.Id, user.Id, note, ct);
        logger.LogInformation("{Manager} made {Creator} the creator of {Count} tasks", user.Id, creator.Id, ids.Count);

        var given = await WithDetails(db.Tasks.AsNoTracking()).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        foreach (var task in given)
            await notifier.TellAsync(task, creator.Id, user.Id, TaskNotificationReason.CreatorChanged, note, ct);
        return Ok(given.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>One entry for the whole request: how many tasks, from whom and to whom. Each task's own history has the rest.</summary>
    private void RecordReassigned(string action, User? to, int count, string? department, IEnumerable<string> from, IEnumerable<string> groups) =>
        db.Audit.Add(action, targetType: to is null ? AuditTargets.Task : AuditTargets.Account, targetId: to?.Id,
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
        var creator = await db.Users.AsNoTracking().FirstAsync(u => u.Id == creatorId, ct);
        var creatorName = creator.DisplayName ?? creator.Email;
        foreach (var task in tasks)
        {
            var before = task.Owner!;
            var why = before.LeftAt is null ? "care s-a mutat în alt departament" : "care a plecat din organizație";
            var text = $"Creator nou: {creatorName}, în locul lui {before.DisplayName ?? before.Email}, {why}";
            task.UserId = creatorId;
            task.OrphanedSince = null;
            task.OrphanedDepartment = null;
            db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = byId, Kind = TaskMessageKind.CreatorChanged,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
        }
        await db.SaveChangesAsync(ct);
        var ids = tasks.Select(t => t.Id).ToList();
        await db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == creatorId).ExecuteDeleteAsync(ct);
    }

    /// <summary>The tasks among these whose creator lost them with a move (other than the one who held them).</summary>
    private async Task<HashSet<Guid>> CreatorsGoneAsync(List<TaskItem> tasks, CancellationToken ct)
    {
        var ids = tasks.Where(t => t.UserId != t.ReassignFromId).Select(t => t.Id).ToList();
        if (ids.Count == 0) return [];
        return (await db.TaskRevocations
                .Where(r => ids.Contains(r.TaskId) && db.Tasks.Any(t => t.Id == r.TaskId && t.UserId == r.UserId))
                .Select(r => r.TaskId)
                .ToListAsync(ct))
            .ToHashSet();
    }

    /// <summary>The open tasks of a department waiting to be reassigned.</summary>
    private IQueryable<TaskItem> WaitingIn(string department) =>
        db.Tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && Like.Lower(t.Department) == Like.Lower(department));

    /// <summary>The waiting tasks of people who had no department: the administrators' to reassign.</summary>
    private IQueryable<TaskItem> WaitingWithoutDepartment() =>
        db.Tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && t.Department == null);

    /// <summary>The open tasks waiting for a new creator, whose creator left this department.</summary>
    private IQueryable<TaskItem> OrphanedIn(string department) =>
        db.Tasks.Where(t => t.OrphanedSince != null && !t.IsCompleted && Like.Lower(t.OrphanedDepartment) == Like.Lower(department));

    /// <summary>The same, for creators who had no department: the administrators'.</summary>
    private IQueryable<TaskItem> OrphanedWithoutDepartment() =>
        db.Tasks.Where(t => t.OrphanedSince != null && !t.IsCompleted && t.OrphanedDepartment == null);

    private static string LevelText(int? level) => level is { } l ? l.ToString(System.Globalization.CultureInfo.InvariantCulture) : "fără nivel";

    private static readonly System.Globalization.CultureInfo Romanian = System.Globalization.CultureInfo.GetCultureInfo("ro-RO");

    private static string DateText(DateOnly? date) => date is { } d ? d.ToString("d MMMM yyyy", Romanian) : "fără termen";

    /// <summary>
    /// Why the task waits, in words: the person who held it left the organization, moved to another department, or,
    /// still in the task's department, was taken out of the task's project.
    /// </summary>
    private static string WhyGone(User from, TaskItem task)
    {
        if (from.LeftAt is not null) return "care a plecat din organizație";
        if (task.Project is { } project && SameDepartment(from.Department, task.Department))
            return $"care a ieșit din proiectul {project.Name}";
        return "care s-a mutat în alt departament";
    }

    /// <summary>
    /// Refuses, in the model state, to give someone tasks of projects they are not in; false when there are none. The
    /// ids of those tasks go under <see cref="OutsideProjectField"/>, so the page can name them.
    /// </summary>
    private async Task<bool> AddOutsideProjectErrorAsync(IReadOnlyCollection<TaskItem> tasks, Guid userId, string field, CancellationToken ct)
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

    private static IQueryable<TaskItem> WithDetails(IQueryable<TaskItem> tasks) =>
        tasks
            .Include(t => t.Owner)
            .Include(t => t.Assignee)
            .Include(t => t.Group)
            .Include(t => t.Project).Include(t => t.Milestone).Include(t => t.TakenOverFrom)
            .Include(t => t.Forwards).ThenInclude(f => f.From)
            .Include(t => t.Forwards).ThenInclude(f => f.ToUser)
            .Include(t => t.Forwards).ThenInclude(f => f.ToGroup)
            .Include(t => t.Attachments).ThenInclude(a => a.UploadedBy)
            .AsSplitQuery();

    /// <param name="department">The department to show. Managers may only name their own.</param>
    /// <param name="today">The caller's local date, so "overdue" and "due today" match what they see. Defaults to today in Romania.</param>
    /// <param name="projectId">Only the tasks of this project, one the caller can see.</param>
    [HttpGet]
    public async Task<ActionResult<TeamResponse>> Get(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] DateOnly? today,
        [FromQuery] Guid? projectId,
        CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();
        if (projectId is { } pid && !await projects.Visible(user, role).AnyAsync(p => p.Id == pid, ct)) return NotFound();

        // With no department named, the caller's own is shown (which may be none at all).
        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;

        List<string> departments;
        if (role == UserRole.Admin) departments = await AllDepartmentsAsync(ct);
        else departments = user.Department is null ? [] : [user.Department];
        var withoutDepartment = role == UserRole.Admin
            ? await WaitingWithoutDepartment().CountAsync(ct) + await OrphanedWithoutDepartment().CountAsync(ct)
            : 0;
        if (requested is null)
            return Ok(new TeamResponse(null, departments, [], TeamStats.Empty, 0, withoutDepartment));
        var toReassign = await WaitingIn(requested).CountAsync(ct) + await OrphanedIn(requested).CountAsync(ct);

        var people = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null && u.Department != null && EF.Functions.ILike(u.Department, Like.Exactly(requested), @"\"))
            .ToListAsync(ct);
        // Open tasks, and those completed in the period the figures cover; the rest is the archive's.
        var now = DateTime.UtcNow;
        var counted = now.AddDays(-30);
        var tasks = await InProject(OpenOrCompletedSince(requested, counted), projectId).AsNoTracking()
            .Select(t => new TaskFacts(t.AssigneeId ?? t.UserId, t.IsCompleted, t.DueDate, t.Priority, t.CompletedAt))
            .ToListAsync(ct);
        var byPerson = tasks.ToLookup(t => t.ResponsibleId);

        var day = ClampToday(today);
        var members = people
            .Select(p => new TeamMember(UserSummary.From(p), p.Role, StatsFor(byPerson[p.Id], day, now)))
            .OrderByDescending(m => m.Stats.Open)
            .ThenBy(m => m.User.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        // Show the department as it is written on the accounts, not as it was typed in the query.
        var name = people.Select(p => p.Department).FirstOrDefault() ?? requested;
        // The totals count every task of the department, also what people who have since moved completed here.
        return Ok(new TeamResponse(name, departments, members, StatsFor(tasks, day, now), toReassign, withoutDepartment));
    }

    /// <summary>
    /// The department's open, dated tasks that fall inside a period, per person: what a calendar of
    /// the team's load is drawn from.
    /// </summary>
    [HttpGet("calendar")]
    public async Task<ActionResult<TeamCalendarResponse>> GetCalendar(
        [FromQuery, Required] DateOnly? from,
        [FromQuery, Required] DateOnly? to,
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] Guid? projectId,
        CancellationToken ct)
    {
        if (from > to || to!.Value.DayNumber - from!.Value.DayNumber > MaxCalendarDays)
        {
            ModelState.AddModelError(nameof(to), $"The period must run forwards and cover at most {MaxCalendarDays} days.");
            return ValidationProblem(ModelState);
        }

        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();
        if (projectId is { } pid && !await projects.Visible(user, role).AnyAsync(p => p.Id == pid, ct)) return NotFound();

        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;
        if (requested is null) return Ok(new TeamCalendarResponse(null, from.Value, to.Value, []));

        var people = await db.Users.AsNoTracking().Include(u => u.Substitute)
            .Where(u => u.LeftAt == null && u.Department != null && EF.Functions.ILike(u.Department, Like.Exactly(requested), @"\"))
            .ToListAsync(ct);
        var open = await InProject(HeldIn(requested), projectId).AsNoTracking()
            .Where(t => !t.IsCompleted)
            .Where(t => t.DueDate == null || (t.DueDate >= from && (t.StartDate ?? t.DueDate) <= to))
            .Select(t => new { ResponsibleId = t.AssigneeId ?? t.UserId, t.Id, t.Title, t.StartDate, t.DueDate, t.Priority })
            .ToListAsync(ct);
        var byPerson = open.ToLookup(t => t.ResponsibleId);

        var members = people
            .Select(p => new CalendarMember(
                UserSummary.From(p),
                byPerson[p.Id]
                    .Where(t => t.DueDate is not null)
                    .OrderBy(t => t.StartDate ?? t.DueDate)
                    .ThenBy(t => t.DueDate)
                    .Select(t => new CalendarTask(t.Id, t.Title, t.StartDate, t.DueDate!.Value, t.Priority))
                    .ToList(),
                byPerson[p.Id].Count(t => t.DueDate is null),
                p is { AwayFrom: { } awayFrom, AwayUntil: { } awayUntil } && awayFrom <= to && awayUntil >= from
                    ? new AbsencePeriod(awayFrom, awayUntil) : null,
                p.AwayFrom <= to && p.AwayUntil >= from && p.Substitute is { LeftAt: null } substitute ? UserSummary.From(substitute) : null))
            .OrderBy(m => m.User.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var name = people.Select(p => p.Department).FirstOrDefault() ?? requested;
        return Ok(new TeamCalendarResponse(name, from.Value, to.Value, members));
    }

    private const int MaxCalendarDays = 92;

    /// <summary>The leave of someone in the manager's department (an administrator: anyone's).</summary>
    [HttpGet("members/{id:guid}/absence")]
    public async Task<ActionResult<AbsenceResponse>> GetAbsence(Guid id, CancellationToken ct)
    {
        var (error, member, _) = await MemberAsync(id, ct);
        return error ?? Ok(await absenceEditor.ToResponseAsync(member!, own: false, ct));
    }

    /// <summary>
    /// Sets or changes the leave of someone who cannot do it themselves, as when they are ill. They and the substitute
    /// are told by email.
    /// </summary>
    [HttpPut("members/{id:guid}/absence")]
    [Atomic]
    public async Task<ActionResult<AbsenceResponse>> SaveAbsence(Guid id, SaveAbsenceRequest request, CancellationToken ct)
    {
        var (error, member, manager) = await MemberAsync(id, ct);
        if (error is not null) return error;
        await absenceEditor.SaveAsync(member!, request, manager!, ModelState, ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await absenceEditor.ToResponseAsync(member!, own: false, ct));
    }

    /// <summary>Ends that person's leave now, or gives up the one to come.</summary>
    [HttpDelete("members/{id:guid}/absence")]
    [Atomic]
    public async Task<ActionResult<AbsenceResponse>> EndAbsence(Guid id, CancellationToken ct)
    {
        var (error, member, manager) = await MemberAsync(id, ct);
        if (error is not null) return error;
        await absenceEditor.EndAsync(member!, manager!, ct);
        return Ok(await absenceEditor.ToResponseAsync(member!, own: false, ct));
    }

    /// <summary>Someone with an account in use whom the caller manages, tracked, and the caller.</summary>
    private async Task<(ActionResult? Error, User? Member, User? Manager)> MemberAsync(Guid id, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return (Unauthorized(), null, null);
        var (user, role) = me.Value;
        if (role == UserRole.User) return (NotAManager(), null, null);
        var member = await db.Users.Include(u => u.Substitute).FirstOrDefaultAsync(u => u.Id == id && u.LeftAt == null, ct);
        if (member is null) return (NotFound(), null, null);
        if (role != UserRole.Admin && !SameDepartment(member.Department, user.Department)) return (OtherDepartment(), null, null);
        return (null, member, user);
    }

    private static IQueryable<TaskItem> InProject(IQueryable<TaskItem> tasks, Guid? projectId) =>
        projectId is { } id ? tasks.Where(t => t.ProjectId == id) : tasks;

    /// <summary>
    /// The workload of each project the department's people are in (or the caller leads, created or is in): open,
    /// overdue and completed tasks, progress, the nearest due dates, each person's load and the risk. The whole project
    /// for its people, its creator and administrators; the department's tasks for a manager who is not in it.
    /// </summary>
    /// <param name="department">For an administrator, the department whose projects to show.</param>
    /// <param name="closed">Also the closed projects.</param>
    [HttpGet("projects")]
    public async Task<ActionResult<TeamProjectsResponse>> GetProjects(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] DateOnly? today,
        [FromQuery] bool closed,
        CancellationToken ct)
    {
        var (error, requested) = await DepartmentToShowAsync(department, ct);
        if (error is not null) return error;
        var (user, role) = (await currentUser.GetAsync(User, ct))!.Value;
        var day = ClampToday(today);
        var now = DateTime.UtcNow;

        var myId = user.Id;
        var inDepartment = requested is null
            ? db.Users.Where(u => false).Select(u => u.Id)
            : db.Users.Where(u => u.LeftAt == null && Like.Lower(u.Department) == Like.Lower(requested)).Select(u => u.Id);
        var mine = ProjectPeople.ProjectsOf(db, myId);
        var list = await projects.Visible(user, role).AsNoTracking()
            .Where(p => closed || p.Status == ProjectStatus.Active)
            .Where(p => p.LeadId == myId || p.CreatedById == myId || mine.Contains(p.Id)
                        || inDepartment.Contains(p.LeadId!.Value)
                        || p.Members.Any(m => inDepartment.Contains(m.UserId))
                        || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId && inDepartment.Contains(m.UserId))))
            .Include(p => p.Lead)
            .ToListAsync(ct);
        if (list.Count == 0) return Ok(new TeamProjectsResponse(requested, []));

        var ids = list.Select(p => p.Id).ToList();
        var myProjects = (await mine.Where(id => ids.Contains(id)).ToListAsync(ct)).ToHashSet();
        var tasks = await db.Tasks.AsNoTracking()
            .Where(t => t.ProjectId != null && ids.Contains(t.ProjectId.Value) && (t.AssigneeId != null || t.GroupId == null))
            .Select(t => new
            {
                ProjectId = t.ProjectId!.Value, t.Id, t.Title, t.Department, t.IsCompleted, t.DueDate, t.CompletedAt, t.MilestoneId,
                ResponsibleId = t.AssigneeId ?? t.UserId,
            })
            .ToListAsync(ct);
        var responsible = tasks.Select(t => t.ResponsibleId).Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => responsible.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var milestonesOf = (await db.ProjectMilestones.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).ToListAsync(ct))
            .ToLookup(m => m.ProjectId);

        var result = new List<ProjectWorkload>();
        foreach (var project in list)
        {
            // Its people, its creator and administrators see all of it; a manager otherwise, the department's part.
            var whole = role == UserRole.Admin || project.CreatedById == myId || myProjects.Contains(project.Id);
            var scope = whole ? null : requested;
            var its = tasks.Where(t => t.ProjectId == project.Id && (scope is null || SameDepartment(t.Department, scope))).ToList();
            var open = its.Where(t => !t.IsCompleted).ToList();
            var completed = its.Count(t => t.IsCompleted);
            var overdue = open.Count(t => t.DueDate < day);
            int? daysLeft = project.EndDate is { } end ? end.DayNumber - day.DayNumber : null;
            var milestones = MilestoneProgress.Ordered(milestonesOf[project.Id])
                .Select(m =>
                {
                    var of = its.Where(t => t.MilestoneId == m.Id).ToList();
                    return MilestoneProgress.From(m, of.Count(t => !t.IsCompleted), of.Count(t => t.IsCompleted),
                        of.Count(t => !t.IsCompleted && t.DueDate < day), day);
                })
                .ToList();
            var lateMilestones = milestones.Count(m => m.State == MilestoneState.Late);
            var (risk, reasons) = project.Status == ProjectStatus.Active
                ? ProjectRisks.Assess(open.Count, overdue, completed, daysLeft, lateMilestones)
                : (ProjectRisk.None, []);
            UserSummary? Person(Guid id) => people.TryGetValue(id, out var u) ? UserSummary.From(u) : null;
            var upcoming = open.Where(t => t.DueDate >= day).OrderBy(t => t.DueDate).ThenBy(t => t.Title).Take(3)
                .Select(t => new ProjectUpcomingTask(t.Id, t.Title, t.DueDate!.Value, Person(t.ResponsibleId)))
                .ToList();
            var load = its.GroupBy(t => t.ResponsibleId)
                .Where(g => people.ContainsKey(g.Key))
                .Select(g => new ProjectPersonLoad(UserSummary.From(people[g.Key]),
                    g.Count(t => !t.IsCompleted), g.Count(t => !t.IsCompleted && t.DueDate < day),
                    g.Count(t => t.IsCompleted && t.CompletedAt >= now.AddDays(-30))))
                .Where(p => p.Open > 0 || p.CompletedLast30Days > 0)
                .OrderByDescending(p => p.Open).ThenBy(p => p.User.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            result.Add(new ProjectWorkload(
                project.Id, project.Name, project.Status, project.Lead is null ? null : UserSummary.From(project.Lead),
                project.StartDate, project.EndDate, scope, open.Count, overdue,
                open.Count(t => t.DueDate >= day && t.DueDate <= day.AddDays(7)), completed,
                its.Count(t => t.IsCompleted && t.CompletedAt >= now.AddDays(-30)),
                its.Count == 0 ? 0 : (int)Math.Round(100.0 * completed / its.Count), daysLeft, risk, reasons, upcoming, load,
                milestones.FirstOrDefault(m => m.State != MilestoneState.Done), lateMilestones));
        }
        return Ok(new TeamProjectsResponse(requested, result
            .OrderByDescending(p => p.Risk).ThenBy(p => p.Status).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList()));
    }

    /// <summary>
    /// The tasks one person is responsible for in the manager's department, in full, for reading: the open ones and
    /// those completed in the last 30 days. Also for someone who has left the department, for what they did there;
    /// older tasks are in the archive.
    /// </summary>
    /// <param name="department">For an administrator, the department to look in; the person's own by default.</param>
    [HttpGet("members/{id:guid}/tasks")]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> GetMemberTasks(
        Guid id, [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var member = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (member is null) return NotFound();
        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        var shown = role == UserRole.Admin ? named ?? member.Department : user.Department;
        if (shown is null) return OtherDepartment();
        if (role != UserRole.Admin && !await HasWorkedInAsync(id, shown, ct)) return OtherDepartment();

        var ids = await OpenOrCompletedSince(shown, DateTime.UtcNow.AddDays(-30))
            .Where(t => t.AssigneeId == id || (t.AssigneeId == null && t.UserId == id))
            .Select(t => t.Id)
            .ToListAsync(ct);
        var tasks = await WithDetails(db.Tasks.AsNoTracking())
            .Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(ct);
        return Ok(tasks.Select(task => TaskResponse.From(task, TaskAccess.Viewer)));
    }

    /// <summary>How many completed tasks a page of the department's archive holds.</summary>
    public const int ArchivePageSize = 50;

    /// <summary>
    /// The department's completed tasks, newest first, a page at a time: everything done in it, also by people who
    /// have since moved to another department. For reading.
    /// </summary>
    /// <param name="department">The department. Managers may only name their own.</param>
    /// <param name="person">Only the tasks this person was responsible for.</param>
    /// <param name="before">The <c>next</c> of the previous page.</param>
    /// <param name="search">Text to look for in the title and the message, ignoring case.</param>
    [HttpGet("archive")]
    public async Task<ActionResult<TaskArchivePage>> GetArchive(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] Guid? person,
        [FromQuery] DateTime? before,
        [FromQuery, StringLength(200)] string? search,
        CancellationToken ct)
    {
        var (error, requested) = await DepartmentToShowAsync(department, ct);
        if (error is not null) return error;
        if (requested is null) return Ok(new TaskArchivePage([], null));

        var completed = db.Tasks.AsNoTracking().Where(t => t.IsCompleted && Like.Lower(t.Department) == Like.Lower(requested));
        if (before is { } cursor)
        {
            // Inclusive by a few ticks: PostgreSQL keeps microseconds, .NET ticks; the client drops the repeat.
            var limit = cursor.ToUniversalTime().AddTicks(10);
            completed = completed.Where(t => (t.CompletedAt ?? t.CreatedAt) < limit);
        }
        if (person is { } personId) completed = completed.Where(t => (t.AssigneeId ?? t.UserId) == personId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{Like.Exactly(search.Trim())}%";
            completed = completed.Where(t => EF.Functions.ILike(t.Title, pattern, @"\")
                                             || (t.Description != null && EF.Functions.ILike(t.Description, pattern, @"\")));
        }

        var ids = await completed
            .OrderByDescending(t => t.CompletedAt ?? t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Select(t => t.Id)
            .Take(ArchivePageSize)
            .ToListAsync(ct);
        var loaded = await WithDetails(db.Tasks.AsNoTracking()).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        var byId = loaded.ToDictionary(t => t.Id);
        var page = ids.Select(i => byId[i]).ToList();
        var next = page.Count == ArchivePageSize ? page[^1].CompletedAt ?? page[^1].CreatedAt : (DateTime?)null;
        return Ok(new TaskArchivePage(page.Select(t => TaskResponse.From(t, TaskAccess.Viewer)).ToList(), next));
    }

    /// <summary>
    /// Whose work the department's archive holds: its people, and those who completed tasks in it and have since
    /// moved, with the department they are in now.
    /// </summary>
    [HttpGet("archive/people")]
    public async Task<ActionResult<IEnumerable<ArchivePerson>>> GetArchivePeople(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department, CancellationToken ct)
    {
        var (error, requested) = await DepartmentToShowAsync(department, ct);
        if (error is not null) return error;
        if (requested is null) return Ok(Array.Empty<ArchivePerson>());

        var responsible = db.Tasks
            .Where(t => t.IsCompleted && Like.Lower(t.Department) == Like.Lower(requested))
            .Select(t => t.AssigneeId ?? t.UserId)
            .Distinct();
        var people = await db.Users.AsNoTracking()
            .Where(u => responsible.Contains(u.Id) || Like.Lower(u.Department) == Like.Lower(requested))
            .ToListAsync(ct);
        return Ok(people
            .Select(u => u.LeftAt is null && SameDepartment(u.Department, requested)
                ? new ArchivePerson(UserSummary.From(u), true, null)
                : new ArchivePerson(UserSummary.From(u), false, u.LeftAt is null ? u.Department : null))
            .OrderByDescending(p => p.IsMember)
            .ThenBy(p => p.User.DisplayName, StringComparer.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// The department a manager may look at: the one named (an administrator, any; a manager, only theirs), or the
    /// caller's own. Null when there is none.
    /// </summary>
    private async Task<(ActionResult? Error, string? Department)> DepartmentToShowAsync(string? department, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return (Unauthorized(), null);
        var (user, role) = me.Value;
        if (role == UserRole.User) return (NotAManager(), null);
        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return (OtherDepartment(), null);
        return (null, named ?? user.Department);
    }

    /// <summary>
    /// <see cref="HeldIn"/>, open or completed since a moment: two queries joined, so each uses its partial index
    /// (an OR of the two would read the whole table).
    /// </summary>
    private IQueryable<TaskItem> OpenOrCompletedSince(string department, DateTime since) =>
        HeldIn(department).Where(t => !t.IsCompleted)
            .Concat(HeldIn(department).Where(t => t.IsCompleted && (t.CompletedAt ?? t.CreatedAt) >= since));

    /// <summary>Whether a person is in a department now, or held tasks in it before moving.</summary>
    private async Task<bool> HasWorkedInAsync(Guid userId, string department, CancellationToken ct) =>
        await db.Users.AnyAsync(u => u.Id == userId && Like.Lower(u.Department) == Like.Lower(department), ct)
        || await db.Tasks.AnyAsync(t => Like.Lower(t.Department) == Like.Lower(department) && (t.AssigneeId ?? t.UserId) == userId, ct);

    /// <summary>
    /// The tasks of a department that someone is responsible for, open or completed (by <see cref="TaskItem.Department"/>):
    /// not those still waiting on a group, which are nobody's yet.
    /// </summary>
    private IQueryable<TaskItem> HeldIn(string department) =>
        db.Tasks.Where(t => Like.Lower(t.Department) == Like.Lower(department) && (t.AssigneeId != null || t.GroupId == null));

    private sealed record TaskFacts(Guid ResponsibleId, bool IsCompleted, DateOnly? DueDate, TaskPriority Priority, DateTime? CompletedAt);

    private static TeamStats StatsFor(IEnumerable<TaskFacts> tasks, DateOnly today, DateTime now)
    {
        var all = tasks.ToList();
        var open = all.Where(t => !t.IsCompleted).ToList();
        return new TeamStats(
            Open: open.Count,
            Overdue: open.Count(t => t.DueDate < today),
            DueToday: open.Count(t => t.DueDate == today),
            DueNext7Days: open.Count(t => t.DueDate > today && t.DueDate <= today.AddDays(7)),
            HighPriorityOpen: open.Count(t => t.Priority == TaskPriority.High),
            CompletedLast7Days: all.Count(t => t.IsCompleted && t.CompletedAt >= now.AddDays(-7)),
            CompletedLast30Days: all.Count(t => t.IsCompleted && t.CompletedAt >= now.AddDays(-30)));
    }

    /// <summary>The caller's date, accepted only within a day of Romania's, where time zones can put it.</summary>
    private static DateOnly ClampToday(DateOnly? requested)
    {
        var serverToday = Absences.Today();
        return requested is { } day && Math.Abs(day.DayNumber - serverToday.DayNumber) <= 1 ? day : serverToday;
    }

    /// <summary>
    /// Downloads a file of a task a team member is responsible for. Managers read their people's
    /// tasks in full, files included, without being part of those tasks.
    /// </summary>
    [HttpGet("members/{id:guid}/tasks/{taskId:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadMemberAttachment(Guid id, Guid taskId, Guid attachmentId, [FromQuery] bool view,
        CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        // A task of the manager's department (an administrator: any), held by that person: also one they completed
        // here before moving to another department.
        var mine = user.Department;
        if (role != UserRole.Admin && (mine is null || !await HasWorkedInAsync(id, mine, ct))) return OtherDepartment();
        var attachment = await db.Attachments.AsNoTracking().FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.TaskId == taskId
            && db.Tasks.Any(t => t.Id == taskId && (t.AssigneeId ?? t.UserId) == id
                && (role == UserRole.Admin || Like.Lower(t.Department) == Like.Lower(mine))), ct);
        if (attachment is null) return NotFound();
        var ownerId = await db.Tasks.Where(t => t.Id == taskId).Select(t => t.UserId).FirstAsync(ct);
        return await AttachmentDownload.SendAsync(this, attachments, attachment, db, await db.Audit.OfTaskAsync(ownerId, ct), logger, view, ct);
    }

    private async Task<List<string>> AllDepartmentsAsync(CancellationToken ct)
    {
        var names = await db.Users.AsNoTracking()
            .Where(u => u.Department != null)
            .Select(u => u.Department!)
            .Distinct()
            .ToListAsync(ct);
        return names
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static bool SameDepartment(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private ObjectResult NotAManager() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only managers can see team workload.");

    private ObjectResult OtherDepartment() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "You can only see your own department.");
}
