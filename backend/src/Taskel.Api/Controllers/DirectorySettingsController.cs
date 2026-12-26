using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>Sign-in with Active Directory accounts over LDAP.</summary>
[Route(RoutePrefix + "directory")]
public class DirectorySettingsController(
    TaskelDbContext db,
    IntegrationSettings settings,
    IDirectoryAuthenticator directory) : IntegrationSettingsControllerBase(db, settings)
{
    [HttpGet]
    public async Task<ActionResult<DirectorySettingsResponse>> GetDirectory(CancellationToken ct) =>
        Ok(await DirectoryResponseAsync(ct));

    [HttpPut]
    public async Task<ActionResult<DirectorySettingsResponse>> SaveDirectory(DirectorySettingsRequest request, CancellationToken ct)
    {
        var options = request.ToOptions();
        if (RefuseRedirectedSecret(IntegrationKinds.Directory, nameof(request.SyncPassword), request.SyncPassword,
                IntegrationSettings.DestinationOf(options)) is { } refusal) return refusal;
        await Settings.SaveDirectoryAsync(options, request.SyncPassword, User.GetUserId(), ct);
        return Ok(await DirectoryResponseAsync(ct));
    }

    [HttpDelete]
    public async Task<ActionResult<DirectorySettingsResponse>> ResetDirectory(CancellationToken ct)
    {
        await Settings.ResetAsync(IntegrationKinds.Directory, ct);
        return Ok(await DirectoryResponseAsync(ct));
    }

    /// <summary>Signs in to the directory with the settings in the form, and shows what Taskel would read. Changes nothing.</summary>
    [HttpPost("test")]
    [EnableRateLimiting(AuthController.LoginRateLimit)]
    public async Task<ActionResult<DirectoryTestResponse>> TestDirectory(DirectoryTestRequest request, CancellationToken ct)
    {
        var options = request.Settings.ToOptions();
        // A test is about the connection; it runs whether or not sign-in is switched on yet.
        options.Enabled = true;
        if (!options.IsUsable)
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Enter the domain controller, the domain and where to look for users.");

        DirectoryUser? found;
        try
        {
            found = await directory.AuthenticateAsync(options, request.Username, request.Password, ct);
        }
        catch (DirectoryUnavailableException ex)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: ex.Message, detail: Reason(ex));
        }

        return Ok(found is null
            ? new DirectoryTestResponse(false, null, null, null, null, null, [])
            : new DirectoryTestResponse(true, found.Email, found.DisplayName, found.Department, found.IsManager, found.IsAdmin,
                found.Groups?.Select(g => g.Name).ToList() ?? []));
    }

    private async Task<DirectorySettingsResponse> DirectoryResponseAsync(CancellationToken ct)
    {
        var d = Settings.Directory;
        return new DirectorySettingsResponse(d.Enabled, d.Host, d.Port, d.Security, d.Domain, d.BaseDn, d.RequiredGroupDn,
            d.DepartmentAttribute, d.ManagerGroupDn, d.AdminGroupDn, d.SyncGroups, d.GroupsBaseDn, d.TimeoutSeconds,
            await StatusAsync(IntegrationKinds.Directory, d.IsUsable, ct),
            d.SyncEnabled, d.SyncUsername, d.SyncIntervalHours, d.SyncMaxChangesPercent);
    }

    /// <summary>The sync's state: whether it can run, when the next run is due, and the last runs, newest first.</summary>
    [HttpGet("sync")]
    public async Task<ActionResult<DirectorySyncStatusResponse>> GetSync(CancellationToken ct) => Ok(await SyncStatusAsync(ct));

    /// <summary>
    /// Compares Taskel's directory accounts with the directory now, and applies what changed, unless more people would
    /// move or leave than the safety limit allows (then <c>force</c> applies it anyway). 409 while a run is in progress.
    /// </summary>
    [HttpPost("sync")]
    public async Task<ActionResult<DirectorySyncRunResponse>> RunSync(
        DirectorySyncRequest request, [FromServices] DirectorySync sync, CancellationToken ct)
    {
        if (!Settings.Directory.CanSync)
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Set up Active Directory sign-in and the sync's service account first.");
        var run = await sync.RunAsync(DirectorySyncTrigger.Manual, User.GetUserId(), request.Force, ct);
        if (run is null)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "A directory sync is already running. Try again in a moment.");
        return Ok((await RunsAsync(r => r.Id == run.Id, 1, ct)).Single());
    }

    private async Task<DirectorySyncStatusResponse> SyncStatusAsync(CancellationToken ct)
    {
        var d = Settings.Directory;
        var runs = await RunsAsync(_ => true, 10, ct);
        var scheduled = d.SyncEnabled && d.CanSync;
        DateTime? next = scheduled
            ? DirectorySyncScheduler.NextRun(runs.FirstOrDefault()?.StartedAt, d, DateTime.UtcNow)
            : null;
        var active = await Db.Users.CountAsync(u => u.DirectoryId != null && u.LeftAt == null, ct);
        return new DirectorySyncStatusResponse(d.CanSync, scheduled, next, DirectorySync.Limit(active, d.SyncMaxChangesPercent), runs);
    }

    private async Task<List<DirectorySyncRunResponse>> RunsAsync(
        System.Linq.Expressions.Expression<Func<DirectorySyncRun, bool>> which, int count, CancellationToken ct)
    {
        var runs = await Db.DirectorySyncRuns.AsNoTracking().Where(which).OrderByDescending(r => r.StartedAt).Take(count)
            .Select(r => new { Run = r, StartedBy = Db.Users.Where(u => u.Id == r.StartedById).Select(u => u.DisplayName ?? u.Email).FirstOrDefault() })
            .ToListAsync(ct);
        return runs.Select(x => new DirectorySyncRunResponse(x.Run.Id, x.Run.StartedAt, x.Run.FinishedAt, x.Run.Trigger, x.StartedBy,
            x.Run.Outcome, x.Run.Checked, x.Run.Updated, x.Run.Moved, x.Run.Left, x.Run.Reactivated, x.Run.Message,
            x.Run.Changes is null ? [] : JsonSerializer.Deserialize<List<DirectorySyncChange>>(x.Run.Changes, ChangesJson) ?? []))
            .ToList();
    }

    private static readonly JsonSerializerOptions ChangesJson = new(JsonSerializerDefaults.Web);
}
