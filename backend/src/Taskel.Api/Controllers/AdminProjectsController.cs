using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>
/// Every project, for the administrators' page: what it is and who leads it, not its tasks. They can only change the
/// lead, as when theirs left; the lead does the rest in Taskel.
/// </summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can see every project.")]
[Route("api/admin/projects")]
[Tags("Admin")]
public class AdminProjectsController(TaskelDbContext db, ProjectNotifier notifier, ILogger<AdminProjectsController> logger) : ControllerBase
{
    /// <summary>All of them, the active ones first.</summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<AdminProject>>> GetAll(CancellationToken ct)
    {
        var projects = await Rows(db.Projects).ToListAsync(ct);
        return Ok(projects.OrderBy(p => p.Status).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
    }

    /// <summary>
    /// Makes someone the project's lead; they are told by email if they were not in it. Whoever led it until now stays
    /// in the project as a member, with their tasks, unless they left the organization.
    /// </summary>
    [HttpPut("{id:guid}/lead")]
    [Atomic]
    public async Task<ActionResult<AdminProject>> ChangeLead(Guid id, ChangeLeadRequest request, CancellationToken ct)
    {
        var project = await db.Projects.Include(p => p.Members).Include(p => p.Lead).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null) return NotFound();
        if (!await db.Users.AnyAsync(u => u.Id == request.LeadId && u.LeftAt == null, ct))
        {
            ModelState.AddModelError(nameof(request.LeadId), "The user does not exist.");
            return ValidationProblem(ModelState);
        }

        if (project.LeadId != request.LeadId)
        {
            var before = await ProjectMoves.PeopleAsync(db, id, ct);
            if (project.Lead is { LeftAt: null } old && !project.Members.Any(m => m.UserId == old.Id))
                project.Members.Add(new ProjectMember { ProjectId = id, UserId = old.Id });
            project.LeadId = request.LeadId;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("{User} made {Lead} the lead of project {Project}", User.GetUserId(), request.LeadId, id);
            if (!before.Contains(request.LeadId)) await notifier.JoinedAsync(id, [request.LeadId], User.GetUserId(), ct);
        }
        return Ok(await Rows(db.Projects.Where(p => p.Id == id)).FirstAsync(ct));
    }

    private static IQueryable<AdminProject> Rows(IQueryable<Project> projects) => projects.AsNoTracking().Select(p => new AdminProject(
        p.Id, p.Name, p.Status,
        p.Lead == null ? null : UserSummary.From(p.Lead), p.CreatedBy == null ? null : UserSummary.From(p.CreatedBy),
        p.StartDate, p.EndDate, p.Members.Count, p.Groups.Count));
}
