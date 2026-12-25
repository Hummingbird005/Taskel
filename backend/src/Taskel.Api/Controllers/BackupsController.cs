using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Audit;
using Taskel.Api.Backups;
using Taskel.Api.Data;

namespace Taskel.Api.Controllers;

/// <param name="Folder">Where copies go, from the server's configuration; null: none are made.</param>
/// <param name="Problem">What keeps them from being made; one of <see cref="BackupProblems"/>, or null.</param>
/// <param name="Running">One is being made now.</param>
/// <param name="NextAt">When the next daily one is due; null when none are made.</param>
/// <param name="LastFailure">The last failure, if no copy was made since.</param>
/// <param name="Disks">How much space is left, as last looked at; empty right after the server started.</param>
/// <param name="Copies">Newest first.</param>
public record BackupsResponse(
    string? Folder, string? Problem, bool Running, BackupPlan Plan, BackupPlan DefaultPlan, DateTime? NextAt,
    BackupFailure? LastFailure, IReadOnlyList<DiskState> Disks, IReadOnlyList<BackupCopy> Copies);

public record UpdateBackupPlanRequest(
    [Required] string Time,
    [property: JsonRequired][Range(1, BackupPlan.MaxDaily)] int KeepDaily,
    [property: JsonRequired][Range(0, BackupPlan.MaxWeekly)] int KeepWeekly,
    [property: JsonRequired][Range(0, BackupPlan.MaxMonthly)] int KeepMonthly);

/// <summary>
/// The copies of the database and files, for administrators. They can be neither downloaded nor restored from here:
/// one holds everything in Taskel, and the other replaces it.
/// </summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can see and make backups.")]
[Route("api/admin/backups")]
public class BackupsController(BackupService backups, BackupWorker worker, TaskelDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<BackupsResponse>> Get(CancellationToken ct)
    {
        // Asked first: a copy that ends meanwhile is then in the list.
        var running = worker.IsRunning;
        var plan = await backups.GetPlanAsync(ct);
        var problem = backups.ConfigurationProblem();
        var copies = await backups.ListAsync(ct);
        return Ok(new BackupsResponse(backups.Folder, problem ?? (copies is null ? BackupProblems.Folder : null), running, plan,
            BackupPlan.Default, backups.Folder is null ? null : plan.NextRun(DateTime.UtcNow),
            await backups.LastFailureAsync(ct), await backups.DisksAsync(DateTime.UtcNow, ct), copies ?? []));
    }

    /// <summary>What needs attention. Does not ask the folder, so it answers at once: the interface asks on every page.</summary>
    [HttpGet("warnings")]
    public Task<BackupWarnings> Warnings(CancellationToken ct) => backups.WarningsAsync(DateTime.UtcNow, ct);

    /// <summary>When copies are made and how many are kept. Those too many are deleted after the next copy.</summary>
    [HttpPut("plan")]
    public async Task<ActionResult<BackupsResponse>> UpdatePlan(UpdateBackupPlanRequest request, CancellationToken ct)
    {
        if (BackupPlan.ParseTime(request.Time) is null)
        {
            ModelState.AddModelError(nameof(request.Time), "The time must look like 02:00.");
            return ValidationProblem(ModelState);
        }
        await backups.SetPlanAsync(new BackupPlan(request.Time, request.KeepDaily, request.KeepWeekly, request.KeepMonthly), ct);
        return await Get(ct);
    }

    /// <summary>Starts a copy; it is made in the background, and the list shows it when it is done.</summary>
    [HttpPost]
    public async Task<ActionResult<BackupsResponse>> Start(CancellationToken ct)
    {
        if (backups.Folder is null)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "No backup folder is configured on the server.");
        if (!worker.Ask())
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "A backup is already being made.");
        db.Audit.Add(AuditActions.BackupStarted, targetType: AuditTargets.Settings, targetName: "backups");
        await db.SaveChangesAsync(ct);
        return Accepted((await Get(ct)).Result is OkObjectResult ok ? ok.Value : null);
    }
}
