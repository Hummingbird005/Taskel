using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>
/// Projects: larger pieces of work with their own people and groups. Everyone sees the projects they are in; managers
/// also those with people of their department; administrators all. Created by people with the <b>Proiecte</b> role;
/// managed by their lead, whoever created them, and administrators.
/// </summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class ProjectsController(TaskelDbContext db, CurrentUser currentUser, ILogger<ProjectsController> logger) : ControllerBase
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
        return CreatedAtAction(nameof(Get), new { id = project.Id }, await DetailAsync(project.Id, me.Value, ct));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ProjectDetail>> Update(Guid id, SaveProjectRequest request, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return Unauthorized();
        var project = await db.Projects.Include(p => p.Members).Include(p => p.Groups).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null || !await Visible(me.Value).AnyAsync(p => p.Id == id, ct)) return NotFound();
        if (!CanManage(project, me.Value)) return CannotManage();

        var (members, groups) = await ValidateAsync(request, project.Id, project.Members.Select(m => m.UserId), ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        Apply(project, request, project.LeadId);
        project.Members.RemoveAll(m => !members.Contains(m.UserId));
        var existing = project.Members.Select(m => m.UserId).ToHashSet();
        project.Members.AddRange(members.Where(u => !existing.Contains(u)).Select(u => new ProjectMember { ProjectId = project.Id, UserId = u }));
        project.Groups.RemoveAll(g => !groups.Contains(g.GroupId));
        var existingGroups = project.Groups.Select(g => g.GroupId).ToHashSet();
        project.Groups.AddRange(groups.Where(g => !existingGroups.Contains(g)).Select(g => new ProjectGroup { ProjectId = project.Id, GroupId = g }));
        await db.SaveChangesAsync(ct);
        return Ok(await DetailAsync(project.Id, me.Value, ct));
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

        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("{User} deleted project {Project}", me.Value.User.Id, project.Id);
        return NoContent();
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

    /// <summary>
    /// The projects the caller may see: all for an administrator; otherwise those they lead or are in (by name or
    /// through a group), and for a manager those with people of their department.
    /// </summary>
    private IQueryable<Project> Visible((User User, UserRole Role) me)
    {
        if (me.Role == UserRole.Admin) return db.Projects;
        var myId = me.User.Id;
        var department = me.Role == UserRole.Manager && !string.IsNullOrWhiteSpace(me.User.Department) ? me.User.Department.Trim() : null;
        return db.Projects.Where(p =>
            p.LeadId == myId
            || p.CreatedById == myId
            || p.Members.Any(m => m.UserId == myId)
            || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId && m.UserId == myId))
            || (department != null
                && (db.Users.Any(u => u.Id == p.LeadId && Like.Lower(u.Department) == Like.Lower(department))
                    || p.Members.Any(m => db.Users.Any(u => u.Id == m.UserId && Like.Lower(u.Department) == Like.Lower(department)))
                    || p.Groups.Any(g => db.GroupMembers.Any(m => m.GroupId == g.GroupId
                        && db.Users.Any(u => u.Id == m.UserId && Like.Lower(u.Department) == Like.Lower(department)))))));
    }

    private static bool CanManage(Project project, (User User, UserRole Role) me) =>
        me.Role == UserRole.Admin
        || project.LeadId == me.User.Id
        || (project.CreatedById == me.User.Id && ProjectRoles.CanCreate(me.User, me.Role));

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

        return new ProjectDetail(
            project.Id, project.Name, project.Description, project.Status,
            project.Lead is null ? null : UserSummary.From(project.Lead), project.StartDate, project.EndDate,
            project.Members.Where(m => m.User is not null).Select(m => UserSummary.From(m.User!))
                .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(),
            project.Groups.Where(g => g.Group is not null).Select(g => GroupSummary.From(g.Group!))
                .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            people.Count,
            project.CreatedBy is null ? null : UserSummary.From(project.CreatedBy), project.CreatedAt, project.ClosedAt,
            people.Contains(myId), CanManage(project, me));
    }

    private ObjectResult CannotManage() =>
        Problem(statusCode: StatusCodes.Status403Forbidden,
            title: "Only the project's lead, whoever created it and administrators can change it.");
}
