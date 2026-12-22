using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Attachments;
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
    ILogger<TeamController> logger)
    : ControllerBase
{
    /// <summary>How long a completed task stays in the team's list.</summary>
    private static readonly TimeSpan RecentlyCompleted = TimeSpan.FromDays(14);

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
    /// Gives tasks from the <b>De realocat</b> list to one person of the department (an administrator: anyone). Each
    /// task's history records who gave it, from whom and to whom; the person is told by email. All or nothing: a task
    /// no longer waiting, or of another department, stops the whole request.
    /// </summary>
    [HttpPost("reassign")]
    public async Task<ActionResult<IEnumerable<TaskResponse>>> Reassign(ReassignRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        var ids = request.TaskIds.Distinct().ToList();
        var tasks = await WithDetails(db.Tasks.Include(t => t.ReassignFrom)).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        if (tasks.Count != ids.Count) return NotFound();
        if (role != UserRole.Admin && tasks.Any(t => !SameDepartment(t.Department, user.Department))) return OtherDepartment();
        if (tasks.Any(t => t.ReassignFromId is null || t.IsCompleted))
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Some of these tasks are no longer waiting to be reassigned: reload the list.");

        var assignee = await db.Users.FirstOrDefaultAsync(u => u.Id == request.AssigneeId && u.LeftAt == null, ct);
        if (assignee is null)
        {
            ModelState.AddModelError(nameof(request.AssigneeId), "The user does not exist.");
            return ValidationProblem(ModelState);
        }
        // A manager gives work within the department: to someone in it, as it is now.
        // All from one department, or all from people who had none.
        if (tasks.Select(t => t.Department?.Trim().ToLowerInvariant()).Distinct().Count() > 1
            || (role != UserRole.Admin && !SameDepartment(assignee.Department, user.Department)))
        {
            ModelState.AddModelError(nameof(request.AssigneeId), "Choose someone in the tasks' department.");
            return ValidationProblem(ModelState);
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var assigneeName = assignee.DisplayName ?? assignee.Email;
        foreach (var task in tasks)
        {
            var fromName = task.ReassignFrom!.DisplayName ?? task.ReassignFrom.Email;
            task.AssigneeId = assignee.Id;
            task.GroupId = null;
            task.WaitingReason = null;
            task.WaitingSince = null;
            var text = $"De la {fromName}, care s-a mutat în alt departament, la {assigneeName}";
            db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = user.Id, Kind = TaskMessageKind.Reassigned,
                Text = note is null ? text : $"{text}\nMesaj: {note}"
            });
            await levels.FitOrDropAsync(task, ct);
        }
        await db.SaveChangesAsync(ct);
        logger.LogInformation("{Manager} reassigned {Count} tasks to {Assignee}", user.Id, tasks.Count, assignee.Id);

        foreach (var task in tasks)
        {
            await db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
            await notifier.TaskReceivedAsync(task, user.Id, TaskNotificationReason.Reassigned, note, ct);
        }
        return Ok(tasks.Select(t => TaskResponse.From(t, TaskAccess.Viewer)));
    }

    /// <summary>The open tasks of a department waiting to be reassigned.</summary>
    private IQueryable<TaskItem> WaitingIn(string department) =>
        db.Tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && Like.Lower(t.Department) == Like.Lower(department));

    /// <summary>The waiting tasks of people who had no department: the administrators' to reassign.</summary>
    private IQueryable<TaskItem> WaitingWithoutDepartment() =>
        db.Tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && t.Department == null);

    private static string LevelText(int? level) => level is { } l ? l.ToString(System.Globalization.CultureInfo.InvariantCulture) : "fără nivel";

    private static readonly System.Globalization.CultureInfo Romanian = System.Globalization.CultureInfo.GetCultureInfo("ro-RO");

    private static string DateText(DateOnly? date) => date is { } d ? d.ToString("d MMMM yyyy", Romanian) : "fără termen";

    private static IQueryable<TaskItem> WithDetails(IQueryable<TaskItem> tasks) =>
        tasks
            .Include(t => t.Owner)
            .Include(t => t.Assignee)
            .Include(t => t.Group)
            .Include(t => t.Forwards).ThenInclude(f => f.From)
            .Include(t => t.Forwards).ThenInclude(f => f.ToUser)
            .Include(t => t.Forwards).ThenInclude(f => f.ToGroup)
            .Include(t => t.Attachments).ThenInclude(a => a.UploadedBy)
            .AsSplitQuery();

    /// <param name="department">The department to show. Managers may only name their own.</param>
    /// <param name="today">The caller's local date, so "overdue" and "due today" match what they see. Defaults to the server's date.</param>
    [HttpGet]
    public async Task<ActionResult<TeamResponse>> Get(
        [FromQuery, StringLength(Models.User.MaxDepartmentLength), SafeText] string? department,
        [FromQuery] DateOnly? today,
        CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var (user, role) = me.Value;
        if (role == UserRole.User) return NotAManager();

        // With no department named, the caller's own is shown (which may be none at all).
        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;

        List<string> departments;
        if (role == UserRole.Admin) departments = await AllDepartmentsAsync(ct);
        else departments = user.Department is null ? [] : [user.Department];
        var withoutDepartment = role == UserRole.Admin ? await WaitingWithoutDepartment().CountAsync(ct) : 0;
        if (requested is null)
            return Ok(new TeamResponse(null, departments, [], TeamStats.Empty, 0, withoutDepartment));
        var toReassign = await WaitingIn(requested).CountAsync(ct);

        var people = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null && u.Department != null && EF.Functions.ILike(u.Department, Like.Exactly(requested)))
            .ToListAsync(ct);
        // Open tasks, and those completed in the period the figures cover; the rest is the archive's.
        var now = DateTime.UtcNow;
        var counted = now.AddDays(-30);
        var tasks = await OpenOrCompletedSince(requested, counted).AsNoTracking()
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

        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;
        if (requested is null) return Ok(new TeamCalendarResponse(null, from.Value, to.Value, []));

        var people = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null && u.Department != null && EF.Functions.ILike(u.Department, Like.Exactly(requested)))
            .ToListAsync(ct);
        var open = await HeldIn(requested).AsNoTracking()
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
                byPerson[p.Id].Count(t => t.DueDate is null)))
            .OrderBy(m => m.User.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var name = people.Select(p => p.Department).FirstOrDefault() ?? requested;
        return Ok(new TeamCalendarResponse(name, from.Value, to.Value, members));
    }

    private const int MaxCalendarDays = 92;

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

    /// <summary>The caller's date, accepted only within a day of the server's, where time zones can put it.</summary>
    private static DateOnly ClampToday(DateOnly? requested)
    {
        var serverToday = DateOnly.FromDateTime(DateTime.UtcNow);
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
        return attachment is null ? NotFound() : await AttachmentDownload.SendAsync(this, attachments, attachment, logger, view, ct);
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
