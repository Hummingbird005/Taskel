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
/// Moving tasks from one person to another, by the manager of their department: those people still hold, and those
/// left behind (<see cref="WaitingTasksController"/>).
/// </summary>
[Route("api/team")]
[Tags("Team")]
public class ReassignmentController(
    TaskelDbContext db, CurrentUser currentUser, TaskNotifier notifier, ReassignNotifier reassignNotifier, PriorityLevels levels,
    ProjectPeople projects, Absences absences, ILogger<ReassignmentController> logger)
    : WaitingTasksController(db, notifier, levels, projects, absences, logger)
{
    protected override bool Everywhere => false;

    protected override async Task<(ActionResult? Error, User? Caller)> CallerAsync(CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return (Unauthorized(), null);
        return me.Value.Role == UserRole.Manager ? (null, me.Value.User) : (NotAManager(), null);
    }

    protected override Task<(ActionResult? Error, string? Department)> ListToShowAsync(string? department, CancellationToken ct) =>
        DepartmentToShowAsync(currentUser, department, ct);

    /// <summary>The validation error listing the ids of the tasks that must stay where they are until colleagues answer.</summary>
    private const string WaitingForAnswersField = "WaitingForAnswers";

    /// <summary>
    /// Takes open tasks from the people of the manager's department who hold them and
    /// gives them to a colleague, whether or not anyone is on leave. Their creators stay the same. Each task's history
    /// records the step; whoever had them and whoever gets them are told by email. All or nothing.
    /// </summary>
    [HttpPost("tasks/reassign")]
    [Atomic]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> ReassignHeld(ReassignHeldRequest request, CancellationToken ct)
    {
        var (refused, caller) = await CallerAsync(ct);
        if (refused is not null) return refused;
        var user = caller!;

        var ids = request.TaskIds.Distinct().ToList();
        await Db.LockTasksAsync(ids, ct);
        var tasks = await TeamTasks.WithDetails(Db.Tasks).Where(t => ids.Contains(t.Id))
            .OrderBy(t => t.DueDate).ThenBy(t => t.PriorityLevel).ThenBy(t => t.CreatedAt).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (tasks.Any(t => !TeamTasks.SameDepartment(t.Department, user.Department))) return OtherDepartment();
        // Completed, waiting in De realocat, or waiting for someone in a group to take it: nobody holds it.
        if (tasks.Any(t => t.IsCompleted || t.ReassignFromId is not null || (t.AssigneeId is null && t.GroupId is not null)))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks are no longer with anyone: reload the list.");

        var assignee = await Db.Users.FirstOrDefaultAsync(u => u.Id == request.AssigneeId && u.LeftAt == null, ct);
        if (assignee is null)
            ModelState.AddModelError(nameof(request.AssigneeId), "The user does not exist.");
        else if (!TeamTasks.SameDepartment(assignee.Department, user.Department))
            ModelState.AddModelError(nameof(request.AssigneeId), "Choose someone in the tasks' department.");
        else if (tasks.Any(t => HolderOf(t).Id == assignee.Id))
            ModelState.AddModelError(nameof(request.AssigneeId), "Some of these tasks are already with this person.");
        else if (tasks.Any(t => t.ParentTaskId is not null && t.UserId == assignee.Id))
            ModelState.AddModelError(nameof(request.AssigneeId), "This person distributed some of these tasks and waits for their answers.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var waiting = await Db.Tasks.Where(t => !t.IsCompleted && t.ParentTaskId != null && ids.Contains(t.ParentTaskId.Value))
            .Select(t => t.ParentTaskId!.Value).Distinct().ToListAsync(ct);
        foreach (var id in waiting) ModelState.AddModelError(WaitingForAnswersField, id.ToString());
        await AddOutsideProjectErrorAsync(tasks, assignee!.Id, nameof(request.AssigneeId), ct);
        // To someone on leave whose substitute is the one who has it: it would come straight back.
        foreach (var projectId in tasks.Select(t => t.ProjectId).Distinct())
        {
            if (await Absences.OutcomeAsync(assignee.Id, user.Id, projectId, ct) is { GoesTo: { } substitute }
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
            Db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Reassigned,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
            moved.Add((task, from, await Absences.RedirectAsync(task, user.Id, ct)));
            await Levels.FitOrDropAsync(task, ct);
            await Db.SaveChangesAsync(ct);
        }
        RecordReassigned(AuditActions.TasksReassigned, assignee, tasks.Count, tasks[0].Department, moved.Select(m => AuditTrail.NameOf(m.From)), []);
        await Db.SaveChangesAsync(ct);
        // Given to someone who had lost them with a move: they see them again.
        await Db.TaskRevocations.Where(r => ids.Contains(r.TaskId) && r.UserId == assignee.Id).ExecuteDeleteAsync(ct);
        logger.LogInformation("{Manager} took {Count} tasks from their holders and gave them to {Assignee}", user.Id, tasks.Count, assignee.Id);

        foreach (var task in tasks) await Db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
        foreach (var part in moved.GroupBy(m => HolderOf(m.Task)))
        {
            var given = part.ToList();
            if (given.Count == 1)
                await Notifier.TaskReceivedAsync(given[0].Task, user.Id, TaskNotificationReason.TakenFromColleague, note, given[0].OnLeave, ct);
            else await reassignNotifier.GivenAsync(part.Key, user, given.Select(m => m.Task.Title).ToList(), note, given[0].OnLeave);
        }
        foreach (var part in moved.GroupBy(m => m.From))
            await reassignNotifier.TakenAsync(part.Key, user, part.Select(m => (m.Task.Title, ProjectNotifier.NameOf(HolderOf(m.Task)))).ToList(),
                note, someTheirs: part.Any(m => m.Task.UserId == part.Key.Id));
        return Ok(tasks.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>Who has a task that is with someone: its assignee, or its creator. Needs its people loaded.</summary>
    private static User HolderOf(TaskItem task) => task.Assignee ?? task.Owner!;
}
