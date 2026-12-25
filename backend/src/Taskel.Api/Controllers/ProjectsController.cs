using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Attachments;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>
/// Projects: larger pieces of work with their own people and groups. Everyone sees the projects they are in; managers
/// also those with people of their department; administrators all. Created by people with the <b>Proiecte</b> role;
/// managed by their lead, whoever created them, and administrators.
/// </summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class ProjectsController(
    TaskelDbContext db, CurrentUser currentUser, ProjectPeople people, TaskNotifier notifier, ProjectNotifier projectNotifier,
    AttachmentStore store, Absences absences,
    ILogger<ProjectsController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<ProjectListItem>>> GetAll([FromQuery] ProjectFilter status, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();

        var projects = Visible(me.Value);
        projects = status switch
        {
            ProjectFilter.Active => projects.Where(p => p.Status == ProjectStatus.Active),
            ProjectFilter.Closed => projects.Where(p => p.Status == ProjectStatus.Closed),
            _ => projects
        };
        var myId = me.Value.User.Id;
        var rows = await projects.AsNoTracking()
            .Select(p => new
            {
                Project = p,
                p.Lead,
                MemberCount = p.Members.Count,
                GroupCount = p.Groups.Count,
                IsMember = p.LeadId == myId || p.Members.Any(m => m.UserId == myId)
                           || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId && m.UserId == myId))
            })
            .ToListAsync(ct);
        return Ok(rows
            .OrderBy(r => r.Project.Status)
            .ThenBy(r => r.Project.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new ProjectListItem(
                r.Project.Id, r.Project.Name, r.Project.Description, r.Project.Status,
                r.Lead is null ? null : UserSummary.From(r.Lead), r.Project.StartDate, r.Project.EndDate,
                r.MemberCount, r.GroupCount, r.IsMember, CanManage(r.Project, me.Value))));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProjectDetail>> Get(Guid id, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        if (!await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        return Ok(await DetailAsync(id, me.Value, ct));
    }

    [HttpPost]
    public async Task<ActionResult<ProjectDetail>> Create(SaveProjectRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        if (!ProjectRoles.CanCreate(me.Value.User, me.Value.Role))
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only people with the Proiecte role can create projects.");

        var (members, groups) = await ValidateAsync(request, null, [], ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var project = new Project
        {
            CreatedById = me.Value.User.Id,
            Members = members.Select(userId => new ProjectMember { UserId = userId }).ToList(),
            Groups = groups.Select(groupId => new ProjectGroup { GroupId = groupId }).ToList()
        };
        Apply(project, request, me.Value.User.Id);
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("{User} created project {Project}", me.Value.User.Id, project.Id);
        await projectNotifier.JoinedAsync(project.Id, await ProjectMoves.PeopleAsync(db, project.Id, ct), me.Value.User.Id, ct);
        return CreatedAtAction(nameof(Get), new { id = project.Id }, await DetailAsync(project.Id, me.Value, ct));
    }

    [HttpPut("{id:guid}")]
    [Atomic]
    public async Task<ActionResult<ProjectDetail>> Update(Guid id, SaveProjectRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var project = await db.Projects.Include(p => p.Members).Include(p => p.Groups).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        if (!CanManage(project, me.Value)) return CannotManage();

        var (members, groups) = await ValidateAsync(request, project.Id, project.Members.Select(m => m.UserId), ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var before = await ProjectMoves.PeopleAsync(db, project.Id, ct);
        Apply(project, request, project.LeadId);
        project.Members.RemoveAll(m => !members.Contains(m.UserId));
        var existing = project.Members.Select(m => m.UserId).ToHashSet();
        project.Members.AddRange(members.Where(u => !existing.Contains(u)).Select(u => new ProjectMember { ProjectId = project.Id, UserId = u }));
        project.Groups.RemoveAll(g => !groups.Contains(g.GroupId));
        var existingGroups = project.Groups.Select(g => g.GroupId).ToHashSet();
        project.Groups.AddRange(groups.Where(g => !existingGroups.Contains(g)).Select(g => new ProjectGroup { ProjectId = project.Id, GroupId = g }));
        await db.SaveChangesAsync(ct);

        // Whoever is no longer in it leaves behind the project tasks they hold, for their manager to reassign.
        var after = await ProjectMoves.PeopleAsync(db, project.Id, ct);
        var left = 0;
        foreach (var userId in before.Except(after)) left += await ProjectMoves.LeaveAsync(db, project.Id, userId, ct);
        if (left > 0) logger.LogInformation("{Count} tasks of project {Project} wait to be reassigned", left, project.Id);
        await projectNotifier.JoinedAsync(project.Id, after.Except(before), me.Value.User.Id, ct);
        return Ok(await DetailAsync(project.Id, me.Value, ct) with { TasksMoved = left });
    }

    /// <summary>
    /// Replaces someone in the project: the new person takes their place (as lead, or a member by name) and everything
    /// they hold and created in it that is still open, those waiting in <b>De realocat</b> included. Each task's history
    /// records the step; the new person is told by email. Completed tasks stay as they were.
    /// </summary>
    [HttpPost("{id:guid}/replace")]
    [Atomic]
    public async Task<ActionResult<ProjectDetail>> Replace(Guid id, ReplaceMemberRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var project = await db.Projects.Include(p => p.Members).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        if (!CanManage(project, me.Value)) return CannotManage();

        var from = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.FromId, ct);
        var to = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == request.ToId && u.LeftAt == null, ct);
        var holdsTasks = await db.Tasks.AnyAsync(t => t.ProjectId == id && !t.IsCompleted
            && (t.AssigneeId == request.FromId || t.UserId == request.FromId || t.ReassignFromId == request.FromId), ct);
        if (from is null || (!holdsTasks && !(await ProjectMoves.PeopleAsync(db, id, ct)).Contains(from.Id)))
            ModelState.AddModelError(nameof(request.FromId), "This person is not in the project.");
        if (to is null) ModelState.AddModelError(nameof(request.ToId), "The user does not exist.");
        else if (to.Id == request.FromId) ModelState.AddModelError(nameof(request.ToId), "Choose someone else.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var wasIn = (await ProjectMoves.PeopleAsync(db, id, ct)).Contains(to!.Id);
        // Their place in the project.
        if (project.LeadId == from!.Id) project.LeadId = to.Id;
        project.Members.RemoveAll(m => m.UserId == from.Id);
        if (project.LeadId != to!.Id && !project.Members.Any(m => m.UserId == to.Id)
            && !await people.IsPersonAsync(id, to.Id, ct))
            project.Members.Add(new ProjectMember { ProjectId = id, UserId = to.Id });

        // Their open tasks in it: those they hold (or left waiting) and those they created.
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var fromName = from.DisplayName ?? from.Email;
        var toName = to.DisplayName ?? to.Email;
        var theirs = db.Tasks.Where(t => t.ProjectId == id && !t.IsCompleted
            && (t.AssigneeId == from.Id || t.UserId == from.Id || t.ReassignFromId == from.Id));
        await db.LockTasksAsync(await theirs.Select(t => t.Id).ToListAsync(ct), ct);
        var tasks = await theirs.Include(t => t.Owner).Include(t => t.Assignee).Include(t => t.Group).Include(t => t.Project).Include(t => t.Milestone).Include(t => t.TakenOverFrom)
            .ToListAsync(ct);
        var received = new List<TaskItem>();
        var created = new List<TaskItem>();
        foreach (var task in tasks)
        {
            var steps = new List<string>();
            var holds = task.AssigneeId == from.Id || task.ReassignFromId == from.Id
                        || (task.UserId == from.Id && task.AssigneeId == null && task.GroupId == null);
            var wasCreator = task.UserId == from.Id;
            if (wasCreator)
            {
                task.UserId = to.Id;
                task.OrphanedSince = null;
                task.OrphanedDepartment = null;
                if (!holds) created.Add(task);
            }
            if (holds)
            {
                if (task.AssigneeId == from.Id || (task.AssigneeId is not null && task.ReassignFromId == from.Id)) task.AssigneeId = to.Id;
                // Its own task stays with its creator, now the new person.
                if (task.AssigneeId == task.UserId) task.AssigneeId = null;
                task.ReassignFromId = null;
                task.ReassignSince = null;
                TaskResponse.MarkTakenOver(task, from.Id, DateTime.UtcNow, TakeoverKind.ProjectReplacement);
                received.Add(task);
            }
            steps.Add(holds && wasCreator
                ? $"De la {fromName} la {toName}, care îl înlocuiește în proiectul {project.Name} și devine și creatorul lui"
                : holds
                    ? $"De la {fromName} la {toName}, care îl înlocuiește în proiectul {project.Name}"
                    : $"Creator nou: {toName}, în locul lui {fromName}, în proiectul {project.Name}");
            db.TaskMessages.Add(new TaskMessage
            {
                TaskId = task.Id, AuthorId = me.Value.User.Id,
                Kind = holds ? TaskMessageKind.Reassigned : TaskMessageKind.CreatorChanged,
                Text = note is null ? steps[0] : $"{steps[0]}\nMesaj: {note}"
            });
        }
        db.Audit.Add(AuditActions.ProjectMemberReplaced, targetType: AuditTargets.Project, targetId: id, targetName: project.Name, changes:
        [
            new AuditChange("member", AuditTrail.NameOf(from), AuditTrail.NameOf(to)),
            new AuditChange("tasks", To: tasks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
        ]);
        await db.SaveChangesAsync(ct);

        // Once the new person is in the project: whoever replaces them during a leave may be in it only as they are.
        var onLeave = new Dictionary<Guid, User>();
        foreach (var task in received)
            if (await absences.RedirectAsync(task, me.Value.User.Id, ct) is { } away) onLeave[task.Id] = away;
        if (onLeave.Count > 0) await db.SaveChangesAsync(ct);

        var ids = tasks.Select(t => t.Id).ToList();
        if (ids.Count > 0)
        {
            // The new person reaches them; the one replaced no longer does.
            await db.TaskRevocations.Where(r => r.UserId == to.Id && ids.Contains(r.TaskId)).ExecuteDeleteAsync(ct);
            await ProjectMoves.RevokeAsync(db, from.Id, ids, DateTime.UtcNow, ct);
        }
        // Whoever left the project with the change leaves behind what they still hold in it.
        if (!(await ProjectMoves.PeopleAsync(db, id, ct)).Contains(from.Id)) await ProjectMoves.LeaveAsync(db, id, from.Id, ct);

        foreach (var task in received)
        {
            await db.Entry(task).Reference(t => t.Assignee).LoadAsync(ct);
            await notifier.TaskReceivedAsync(task, me.Value.User.Id, TaskNotificationReason.Reassigned, note, onLeave.GetValueOrDefault(task.Id), ct);
        }
        foreach (var task in created)
            await notifier.TellAsync(task, to.Id, me.Value.User.Id, TaskNotificationReason.CreatorChanged, note, ct);
        if (!wasIn) await projectNotifier.JoinedAsync(id, [to.Id], me.Value.User.Id, ct);
        logger.LogInformation("{User} replaced {From} with {To} in project {Project}: {Count} tasks", me.Value.User.Id, from.Id, to.Id, id, ids.Count);
        return Ok(await DetailAsync(id, me.Value, ct) with { TasksMoved = ids.Count });
    }

    /// <summary>Closes the project: it takes no new tasks; everything in it stays.</summary>
    [HttpPost("{id:guid}/close")]
    public Task<ActionResult<ProjectDetail>> Close(Guid id, CancellationToken ct) => SetStatusAsync(id, ProjectStatus.Closed, ct);

    [HttpPost("{id:guid}/reopen")]
    public Task<ActionResult<ProjectDetail>> Reopen(Guid id, CancellationToken ct) => SetStatusAsync(id, ProjectStatus.Active, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        if (!CanManage(project, me.Value)) return CannotManage();

        var files = await db.ProjectFiles.Where(f => f.ProjectId == id).Select(f => f.StoredName).ToListAsync(ct);
        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);
        // The rows went with the project; their content goes from disk.
        foreach (var file in files) store.Delete(file);
        logger.LogInformation("{User} deleted project {Project}", me.Value.User.Id, project.Id);
        return NoContent();
    }

    /// <summary>Adds a milestone to the project. Only whoever manages it, and only while it is active.</summary>
    [HttpPost("{id:guid}/milestones")]
    public async Task<ActionResult<ProjectDetail>> AddMilestone(Guid id, SaveMilestoneRequest request, CancellationToken ct)
    {
        var (error, project, me) = await ManagedAsync(id, ct);
        if (error is not null) return error;
        if (await db.ProjectMilestones.CountAsync(m => m.ProjectId == id, ct) >= ProjectMilestone.MaxPerProject)
        {
            ModelState.AddModelError(nameof(request.Name), $"A project has at most {ProjectMilestone.MaxPerProject} milestones.");
            return ValidationProblem(ModelState);
        }
        db.ProjectMilestones.Add(new ProjectMilestone { ProjectId = project!.Id, Name = request.Name.Trim(), DueDate = request.DueDate });
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(id, me!.Value, ct));
    }

    /// <summary>Renames a milestone or moves its due date.</summary>
    [HttpPut("{id:guid}/milestones/{milestoneId:guid}")]
    public async Task<ActionResult<ProjectDetail>> UpdateMilestone(Guid id, Guid milestoneId, SaveMilestoneRequest request, CancellationToken ct)
    {
        var (error, _, me) = await ManagedAsync(id, ct);
        if (error is not null) return error;
        var milestone = await db.ProjectMilestones.FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == id, ct);
        if (milestone is null) return NotFound();
        milestone.Name = request.Name.Trim();
        milestone.DueDate = request.DueDate;
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(id, me!.Value, ct));
    }

    /// <summary>Deletes a milestone: its tasks stay in the project, without a milestone.</summary>
    [HttpDelete("{id:guid}/milestones/{milestoneId:guid}")]
    public async Task<ActionResult<ProjectDetail>> DeleteMilestone(Guid id, Guid milestoneId, CancellationToken ct)
    {
        var (error, _, me) = await ManagedAsync(id, ct);
        if (error is not null) return error;
        var milestone = await db.ProjectMilestones.FirstOrDefaultAsync(m => m.Id == milestoneId && m.ProjectId == id, ct);
        if (milestone is null) return NotFound();
        db.ProjectMilestones.Remove(milestone);
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(id, me!.Value, ct));
    }

    /// <summary>The project, when the caller may change it and it is active; the error otherwise.</summary>
    private async Task<(ActionResult? Error, Project? Project, (User User, UserRole Role)? Me)> ManagedAsync(Guid id, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return (Unauthorized(), null, null);
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return (NotFound(), null, null);
        if (!CanManage(project, me.Value)) return (CannotManage(), null, null);
        if (project.Status == ProjectStatus.Closed)
            return (Problem(statusCode: StatusCodes.Status409Conflict, title: "The project is closed: reopen it to change its milestones."), null, null);
        return (null, project, me);
    }

    private async Task<ActionResult<ProjectDetail>> SetStatusAsync(Guid id, ProjectStatus status, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        if (!CanManage(project, me.Value)) return CannotManage();

        if (project.Status != status)
        {
            project.Status = status;
            project.ClosedAt = status == ProjectStatus.Closed ? DateTime.UtcNow : null;
            await db.SaveChangesAsync(ct);
        }
        return Ok(await DetailAsync(project.Id, me.Value, ct));
    }

    private IQueryable<Project> Visible((User User, UserRole Role) me) => people.Visible(me.User, me.Role);

    private static bool CanManage(Project project, (User User, UserRole Role) me) =>
        ProjectPeople.CanManage(project, me.User, me.Role);

    private static void Apply(Project project, SaveProjectRequest request, Guid? defaultLead)
    {
        project.Name = request.Name.Trim();
        project.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        project.LeadId = request.LeadId ?? defaultLead;
        project.StartDate = request.StartDate;
        project.EndDate = request.EndDate;
    }

    /// <summary>
    /// Checks the name, the lead, the people and the groups. Anyone in the organization may be in a project; members
    /// already in it (<paramref name="keep"/>) may stay even if they have since left, until removed.
    /// </summary>
    private async Task<(HashSet<Guid> Members, HashSet<Guid> Groups)> ValidateAsync(
        SaveProjectRequest request, Guid? exceptId, IEnumerable<Guid> keep, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (await db.Projects.AnyAsync(p => p.Id != exceptId && Like.Lower(p.Name) == Like.Lower(name), ct))
            ModelState.AddModelError(nameof(SaveProjectRequest.Name), "There is already a project with this name.");

        if (request.LeadId is { } leadId && !await db.Users.AnyAsync(u => u.Id == leadId && u.LeftAt == null, ct))
            ModelState.AddModelError(nameof(SaveProjectRequest.LeadId), "The lead does not exist.");

        var members = request.MemberIds.ToHashSet();
        var kept = keep.ToHashSet();
        var toCheck = members.Where(u => !kept.Contains(u)).ToList();
        if (await db.Users.CountAsync(u => toCheck.Contains(u.Id) && u.LeftAt == null, ct) != toCheck.Count)
            ModelState.AddModelError(nameof(SaveProjectRequest.MemberIds), "Some of the members do not exist.");

        var groups = request.GroupIds.ToHashSet();
        if (await db.Groups.CountAsync(g => groups.Contains(g.Id), ct) != groups.Count)
            ModelState.AddModelError(nameof(SaveProjectRequest.GroupIds), "Some of the groups do not exist.");
        return (members, groups);
    }

    private async Task<ProjectDetail> DetailAsync(Guid id, (User User, UserRole Role) me, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking()
            .Include(p => p.Lead).Include(p => p.CreatedBy)
            .Include(p => p.Members).ThenInclude(m => m.User)
            .Include(p => p.Groups).ThenInclude(g => g.Group)
            .AsSplitQuery()
            .FirstAsync(p => p.Id == id, ct);
        var groupIds = project.Groups.Select(g => g.GroupId).ToList();
        var fromGroups = await db.GroupMembers.Where(m => groupIds.Contains(m.GroupId) && m.User!.LeftAt == null)
            .Select(m => m.UserId).Distinct().ToListAsync(ct);
        var people = fromGroups.Concat(project.Members.Where(m => m.User!.LeftAt == null).Select(m => m.UserId)).ToHashSet();
        if (project.Lead is { LeftAt: null }) people.Add(project.Lead.Id);
        var myId = me.User.Id;
        var everyone = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToListAsync(ct);
        var milestones = await MilestonesAsync(project, me, ct);

        return new ProjectDetail(
            project.Id, project.Name, project.Description, project.Status,
            project.Lead is null ? null : UserSummary.From(project.Lead), project.StartDate, project.EndDate,
            project.Members.Where(m => m.User is not null).Select(m => UserSummary.From(m.User!))
                .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            project.Groups.Where(g => g.Group is not null).Select(g => GroupSummary.From(g.Group!))
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            people.Count,
            project.CreatedBy is null ? null : UserSummary.From(project.CreatedBy), project.CreatedAt, project.ClosedAt,
            people.Contains(myId), CanManage(project, me),
            everyone.Select(UserSummary.From).OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            Milestones: milestones);
    }

    /// <summary>
    /// The project's milestones in order, with the progress of their tasks as far as the caller sees them: all of them
    /// for its people, creator and administrators, the department's for a manager who is not in it.
    /// </summary>
    private async Task<List<MilestoneProgress>> MilestonesAsync(Project project, (User User, UserRole Role) me, CancellationToken ct)
    {
        var milestones = await db.ProjectMilestones.AsNoTracking().Where(m => m.ProjectId == project.Id).ToListAsync(ct);
        if (milestones.Count == 0) return [];
        var scope = await people.TaskScopeAsync(project.Id, me.User, me.Role, ct);
        var department = scope?.Department;
        var tasks = db.Tasks.Where(t => t.ProjectId == project.Id && t.MilestoneId != null);
        if (scope is null) tasks = tasks.Where(t => false);
        else if (department is not null) tasks = tasks.Where(t => Like.Lower(t.Department) == Like.Lower(department));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var counts = await tasks
            .GroupBy(t => t.MilestoneId!.Value)
            .Select(g => new
            {
                Id = g.Key,
                Open = g.Count(t => !t.IsCompleted),
                Completed = g.Count(t => t.IsCompleted),
                Overdue = g.Count(t => !t.IsCompleted && t.DueDate < today),
            })
            .ToDictionaryAsync(c => c.Id, ct);
        return MilestoneProgress.Ordered(milestones)
            .Select(m => counts.TryGetValue(m.Id, out var c)
                ? MilestoneProgress.From(m, c.Open, c.Completed, c.Overdue, today)
                : MilestoneProgress.From(m, 0, 0, 0, today))
            .ToList();
    }

    private ObjectResult CannotManage() =>
        Problem(statusCode: StatusCodes.Status403Forbidden,
            title: "Only the project's lead, whoever created it and administrators can change it.");
}
