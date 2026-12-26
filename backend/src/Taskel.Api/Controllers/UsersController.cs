using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;
using Taskel.Api.Services;
using Taskel.Api.Validation;

namespace Taskel.Api.Controllers;

/// <summary>The people a task can be assigned to, by name and email only: searched, or every account.</summary>
[ApiController]
[Authorize]
[Route("api/[controller]")]
public class UsersController(TaskelDbContext db, Absences absences) : ControllerBase
{
    /// <summary>
    /// With <paramref name="search"/>: up to <see cref="SearchLimit"/> people whose name or email contains the
    /// text, ignoring case and diacritics, those whose name starts with it first. This is what pickers use, so
    /// a sign-in does not download every account. Without it: every account, as before.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IEnumerable<UserSummary>>> GetAll(
        [FromQuery, StringLength(MaxSearchLength), SafeText] string? search, CancellationToken ct)
    {
        // An empty or blank search finds nobody; it does not fall back to every account.
        if (search is not null || Request.Query.ContainsKey(nameof(search))) return Ok(await SearchAsync(search ?? "", ct));

        var users = await db.Users.AsNoTracking().Where(u => u.LeftAt == null).ToListAsync(ct);
        return Ok(users.Select(UserSummary.From)
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(u => u.Email, StringComparer.Ordinal));
    }

    private async Task<IEnumerable<UserSummary>> SearchAsync(string search, CancellationToken ct)
    {
        var text = Like.Exactly(Like.Fold(search.Trim()).ToLowerInvariant());
        if (text.Length == 0) return [];
        var contains = $"%{text}%";
        var startsWith = $"{text}%";

        var users = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null && EF.Functions.Like(u.SearchText, contains, @"\"))
            .OrderByDescending(u => EF.Functions.Like(u.SearchText, startsWith, @"\"))
            .ThenBy(u => u.DisplayName ?? u.Email)
            .ThenBy(u => u.Email)
            .Take(SearchLimit)
            .ToListAsync(ct);
        return users.Select(UserSummary.From);
    }

    /// <summary>How many people a search returns at most.</summary>
    public const int SearchLimit = 20;
    private const int MaxSearchLength = 100;

    /// <summary>
    /// How many open tasks a user already has in a period, so whoever is about to give them
    /// another can be warned. Only the number is returned, never the tasks.
    /// A task occupies its interval, or its due date alone when it has no start date.
    /// </summary>
    /// <param name="excludeTaskId">A task to leave out, when checking for the task being edited.</param>
    [HttpGet("{id:guid}/workload")]
    public async Task<ActionResult<UserWorkloadResponse>> GetWorkload(
        Guid id,
        [FromQuery, Required] DateOnly? from,
        [FromQuery, Required] DateOnly? to,
        [FromQuery] Guid? excludeTaskId,
        CancellationToken ct)
    {
        if (from > to || to!.Value.DayNumber - from!.Value.DayNumber > MaxWorkloadDays)
        {
            ModelState.AddModelError(nameof(to), $"The period must run forwards and cover at most {MaxWorkloadDays} days.");
            return ValidationProblem(ModelState);
        }
        if (!await db.Users.AnyAsync(u => u.Id == id, ct)) return NotFound();

        var count = await db.Tasks.AsNoTracking()
            .Where(t => !t.IsCompleted && t.DueDate != null && t.Id != excludeTaskId)
            .Where(t => (t.AssigneeId == id || (t.AssigneeId == null && t.GroupId == null && t.UserId == id)) && t.ReassignFromId == null)
            .CountAsync(t => t.DueDate >= from && (t.StartDate ?? t.DueDate) <= to, ct);
        return Ok(new UserWorkloadResponse(count));
    }

    private const int MaxWorkloadDays = 366;

    /// <summary>
    /// Whether someone is on leave, and what then happens to a task the caller gives them today: it goes to their
    /// substitute, or stays with them and why.
    /// </summary>
    /// <param name="projectId">The project the task is in, if any: a substitute outside it does not get it.</param>
    [HttpGet("{id:guid}/absence")]
    public async Task<ActionResult<UserAbsenceResponse>> GetAbsence(Guid id, [FromQuery] Guid? projectId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id, ct)) return NotFound();
        var outcome = await absences.OutcomeAsync(id, User.GetUserId(), projectId, ct);
        return Ok(outcome is null
            ? new UserAbsenceResponse(null, null, null)
            : new UserAbsenceResponse(outcome.Away.AwayUntil, outcome.GoesTo is null ? null : UserSummary.From(outcome.GoesTo), outcome.Kept));
    }
}
