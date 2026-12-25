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
/// What waits in <b>De realocat</b> in every department, and what people without a department left behind, for the
/// administrators' page. The only tasks they read as administrators.
/// </summary>
[AdminOnly("Only administrators can reassign the tasks of every department.")]
[Route("api/admin")]
[Tags("Admin")]
public class AdminReassignmentController(
    TaskelDbContext db, CurrentUser currentUser, TaskNotifier notifier, PriorityLevels levels, ProjectPeople projects,
    Absences absences, AttachmentStore attachments, ILogger<AdminReassignmentController> logger)
    : WaitingTasksController(db, notifier, levels, projects, absences, logger)
{
    protected override bool Everywhere => true;

    protected override async Task<(ActionResult? Error, User? Caller)> CallerAsync(CancellationToken ct) =>
        await currentUser.GetAsync(User, ct) is { } me ? (null, me.User) : (Unauthorized(), null);

    protected override Task<(ActionResult? Error, string? Department)> ListToShowAsync(string? department, CancellationToken ct) =>
        Task.FromResult<(ActionResult?, string?)>((null, string.IsNullOrWhiteSpace(department) ? null : department.Trim()));

    /// <summary>The departments where something waits; those of people without a department first, then by name.</summary>
    [HttpGet("reassign/departments")]
    public async Task<ActionResult<IEnumerable<WaitingDepartment>>> GetDepartments(CancellationToken ct)
    {
        var held = await Db.Tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted)
            .GroupBy(t => t.Department).Select(g => new { Department = g.Key, Count = g.Count() }).ToListAsync(ct);
        var created = await Db.Tasks.Where(t => t.OrphanedSince != null && !t.IsCompleted)
            .GroupBy(t => t.OrphanedDepartment).Select(g => new { Department = g.Key, Count = g.Count() }).ToListAsync(ct);
        var managed = await Db.Users.Where(u => u.LeftAt == null && u.Role == UserRole.Manager && u.Department != null)
            .Select(u => u.Department!).Distinct().ToListAsync(ct);
        return Ok(held.Concat(created)
            .GroupBy(d => d.Department ?? "", StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new WaitingDepartment(g.Key.Length == 0 ? null : g.Key, g.Sum(d => d.Count),
                managed.Any(m => TeamTasks.SameDepartment(m, g.Key)))));
    }

    /// <summary>Downloads a file of a task while it waits: whoever gives it to someone may read it first.</summary>
    [HttpGet("reassign/tasks/{taskId:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadAttachment(Guid taskId, Guid attachmentId, [FromQuery] bool view, CancellationToken ct)
    {
        var ownerId = await Db.Tasks
            .Where(t => t.Id == taskId && !t.IsCompleted && (t.ReassignFromId != null || t.OrphanedSince != null))
            .Select(t => (Guid?)t.UserId).FirstOrDefaultAsync(ct);
        var attachment = await Db.Attachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attachmentId && a.TaskId == taskId, ct);
        if (ownerId is null || attachment is null) return NotFound();
        return await AttachmentDownload.SendAsync(this, attachments, attachment, Db, await Db.Audit.OfTaskAsync(ownerId.Value, ct), logger, view, ct);
    }
}
