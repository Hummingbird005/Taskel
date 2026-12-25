using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>The caller's own leave: when they are away and who gets their tasks. See <see cref="AbsenceEditor"/>.</summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class AbsenceController(TaskelDbContext db, AbsenceEditor editor) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AbsenceResponse>> Get(CancellationToken ct) =>
        await LoadAsync(ct) is { } user ? Ok(await editor.ToResponseAsync(user, own: true, ct)) : Unauthorized();

    /// <summary>
    /// Sets the leave, or changes the one there is. The substitute is told by email when chosen and when the period
    /// changes; nobody has to accept.
    /// </summary>
    [HttpPut]
    [Atomic]
    public async Task<ActionResult<AbsenceResponse>> Save(SaveAbsenceRequest request, CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        await editor.SaveAsync(user, request, user, ModelState, ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return Ok(await editor.ToResponseAsync(user, own: true, ct));
    }

    /// <summary>Ends the leave now, or gives up the one to come. The tasks the substitute got stay with them.</summary>
    [HttpDelete]
    [Atomic]
    public async Task<ActionResult<AbsenceResponse>> End(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        await editor.EndAsync(user, user, ct);
        return Ok(await editor.ToResponseAsync(user, own: true, ct));
    }

    /// <summary>The summary on return was seen: it is not shown again.</summary>
    [HttpDelete("summary")]
    public async Task<ActionResult<AbsenceResponse>> SummarySeen(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        // During a leave there is nothing to see yet, and it must not be lost.
        if (!AbsenceEditor.HasLeave(user))
        {
            user.AwaySetAt = null;
            await db.SaveChangesAsync(ct);
        }
        return Ok(await editor.ToResponseAsync(user, own: true, ct));
    }

    /// <summary>The caller's open tasks, for choosing the ones the substitute takes over.</summary>
    [HttpGet("handover")]
    public async Task<ActionResult<HandoverResponse>> GetHandover(CancellationToken ct) =>
        await LoadAsync(ct) is { } user ? Ok(await editor.HandoverAsync(user, ct)) : Unauthorized();

    /// <summary>
    /// Gives open tasks to the substitute now, whenever the leave starts, and tells them in one email. All or nothing.
    /// Returns what is left to hand over.
    /// </summary>
    [HttpPost("handover")]
    [Atomic]
    public async Task<ActionResult<HandoverResponse>> HandOver(HandoverRequest request, CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        if (!await editor.HandOverAsync(user, request.TaskIds, ct))
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Some of these tasks can no longer be handed over: reload the list.");
        return Ok(await editor.HandoverAsync(user, ct));
    }

    private async Task<User?> LoadAsync(CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await db.Users.Include(u => u.Substitute).FirstOrDefaultAsync(u => u.Id == userId, ct);
    }
}
