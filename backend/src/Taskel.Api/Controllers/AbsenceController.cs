using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>The caller's own leave: when they are away and who gets their new tasks. See <see cref="Absences"/>.</summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class AbsenceController(TaskelDbContext db, AbsenceNotifier notifier) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AbsenceResponse>> Get(CancellationToken ct) =>
        await LoadAsync(ct) is { } user ? Ok(await ToResponseAsync(user, ct)) : Unauthorized();

    /// <summary>
    /// Sets the leave, or changes the one there is. The substitute is told by email when chosen and when the period
    /// changes; nobody has to accept.
    /// </summary>
    [HttpPut]
    public async Task<ActionResult<AbsenceResponse>> Save(SaveAbsenceRequest request, CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        var (from, until) = (request.From!.Value, request.Until!.Value);
        if (until < from)
            ModelState.AddModelError(nameof(request.Until), "The last day must not be before the first.");
        else if (until.DayNumber - from.DayNumber >= Absences.MaxDays)
            ModelState.AddModelError(nameof(request.Until), $"A leave can be at most {Absences.MaxDays} days long.");
        else if (until < Absences.Today())
            ModelState.AddModelError(nameof(request.Until), "The leave is already over.");
        else if (from.DayNumber - Absences.Today().DayNumber > Absences.MaxDays)
            ModelState.AddModelError(nameof(request.From), "The leave starts too far in the future.");
        User? substitute = null;
        if (request.SubstituteId is { } substituteId)
        {
            substitute = await db.Users.FirstOrDefaultAsync(u => u.Id == substituteId && u.LeftAt == null, ct);
            if (substitute is null) ModelState.AddModelError(nameof(request.SubstituteId), "The user does not exist.");
            else if (substituteId == user.Id) ModelState.AddModelError(nameof(request.SubstituteId), "Choose someone else as your substitute.");
        }
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var changed = (user.AwayFrom, user.AwayUntil, user.SubstituteId) != (from, until, substitute?.Id);
        user.AwayFrom = from;
        user.AwayUntil = until;
        user.SubstituteId = substitute?.Id;
        user.Substitute = substitute;
        await db.SaveChangesAsync(ct);
        if (changed && substitute is not null) await notifier.ChosenAsync(user, substitute);
        return Ok(await ToResponseAsync(user, ct));
    }

    /// <summary>Ends the leave now, or gives up the one to come. The tasks the substitute got stay with them.</summary>
    [HttpDelete]
    public async Task<ActionResult<AbsenceResponse>> End(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } user) return Unauthorized();
        user.AwayFrom = null;
        user.AwayUntil = null;
        user.SubstituteId = null;
        user.Substitute = null;
        await db.SaveChangesAsync(ct);
        return Ok(await ToResponseAsync(user, ct));
    }

    private async Task<User?> LoadAsync(CancellationToken ct)
    {
        var userId = User.GetUserId();
        return await db.Users.Include(u => u.Substitute).FirstOrDefaultAsync(u => u.Id == userId, ct);
    }

    private async Task<AbsenceResponse> ToResponseAsync(User user, CancellationToken ct)
    {
        var today = Absences.Today();
        var replaced = await db.Users.AsNoTracking()
            .Where(u => u.SubstituteId == user.Id && u.LeftAt == null && u.AwayUntil >= today)
            .OrderBy(u => u.AwayFrom).ThenBy(u => u.Email)
            .ToListAsync(ct);
        var replacing = replaced.Select(u => new ReplacedPerson(UserSummary.From(u), u.AwayFrom!.Value, u.AwayUntil!.Value)).ToList();
        // One that is over is as good as none.
        if (user is not { AwayFrom: { } from, AwayUntil: { } until } || until < today)
            return new AbsenceResponse(null, null, false, null, null, replacing);

        var substitute = user.Substitute;
        var both = substitute is { AwayFrom: { } theirFrom, AwayUntil: { } theirUntil }
                   && theirFrom <= until && theirUntil >= from && theirUntil >= today
            ? new AbsencePeriod(theirFrom, theirUntil)
            : null;
        return new AbsenceResponse(from, until, Absences.IsAway(user, today),
            substitute is null ? null : UserSummary.From(substitute), both, replacing);
    }
}
