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
    ProjectPeople projects, AbsenceEditor absenceEditor, ILogger<TeamController> logger)
    : DepartmentController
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
        if (named is not null && role != UserRole.Admin && !TeamTasks.SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;
        if (requested is null) return Ok(Array.Empty<TaskResponse>());

        // The ids first, then the details by id: the split queries of the details would each repeat the union.
        var ids = await OpenOrCompletedSince(requested, DateTime.UtcNow - RecentlyCompleted).Select(t => t.Id).ToListAsync(ct);
        var tasks = await TeamTasks.WithDetails(db.Tasks.AsNoTracking())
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

        var task = await TeamTasks.WithDetails(db.Tasks).FirstOrDefaultAsync(t => t.Id == taskId, ct);
        // A task waiting for a group is nobody's yet: it has no one to manage.
        var responsibleId = task?.AssigneeId ?? (task is { GroupId: null } ? task.UserId : null);
        if (task is null || responsibleId is null) return NotFound();
        var responsible = await db.Users.AsNoTracking().FirstAsync(u => u.Id == responsibleId, ct);
        if (role != UserRole.Admin && !TeamTasks.SameDepartment(task.Department, user.Department)) return OtherDepartment();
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

    private static string LevelText(int? level) => level is { } l ? l.ToString(System.Globalization.CultureInfo.InvariantCulture) : "fără nivel";

    private static readonly System.Globalization.CultureInfo Romanian = System.Globalization.CultureInfo.GetCultureInfo("ro-RO");

    private static string DateText(DateOnly? date) => date is { } d ? d.ToString("d MMMM yyyy", Romanian) : "fără termen";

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
        if (named is not null && role != UserRole.Admin && !TeamTasks.SameDepartment(named, user.Department)) return OtherDepartment();
        var requested = named ?? user.Department;

        List<string> departments;
        if (role == UserRole.Admin) departments = await AllDepartmentsAsync(ct);
        else departments = user.Department is null ? [] : [user.Department];
        var withoutDepartment = role == UserRole.Admin
            ? await db.Tasks.WaitingWithoutDepartment().CountAsync(ct) + await db.Tasks.OrphanedWithoutDepartment().CountAsync(ct)
            : 0;
        if (requested is null)
            return Ok(new TeamResponse(null, departments, [], TeamStats.Empty, 0, withoutDepartment));
        var toReassign = await db.Tasks.WaitingIn(requested).CountAsync(ct) + await db.Tasks.OrphanedIn(requested).CountAsync(ct);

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
        if (named is not null && role != UserRole.Admin && !TeamTasks.SameDepartment(named, user.Department)) return OtherDepartment();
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
        if (role != UserRole.Admin && !TeamTasks.SameDepartment(member.Department, user.Department)) return (OtherDepartment(), null, null);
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
        var (error, requested) = await DepartmentToShowAsync(currentUser, department, ct);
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
            var its = tasks.Where(t => t.ProjectId == project.Id && (scope is null || TeamTasks.SameDepartment(t.Department, scope))).ToList();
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
        var tasks = await TeamTasks.WithDetails(db.Tasks.AsNoTracking())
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
        var (error, requested) = await DepartmentToShowAsync(currentUser, department, ct);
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
        var loaded = await TeamTasks.WithDetails(db.Tasks.AsNoTracking()).Where(t => ids.Contains(t.Id)).ToListAsync(ct);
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
        var (error, requested) = await DepartmentToShowAsync(currentUser, department, ct);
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
            .Select(u => u.LeftAt is null && TeamTasks.SameDepartment(u.Department, requested)
                ? new ArchivePerson(UserSummary.From(u), true, null)
                : new ArchivePerson(UserSummary.From(u), false, u.LeftAt is null ? u.Department : null))
            .OrderByDescending(p => p.IsMember)
            .ThenBy(p => p.User.DisplayName, StringComparer.CurrentCultureIgnoreCase));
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
}
