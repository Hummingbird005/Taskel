using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>The audit log, for administrators: read and exported, never changed.</summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can read the audit log.")]
[Route("api/admin/audit")]
public class AuditController(TaskelDbContext db) : ControllerBase
{
    public const int PageSize = 50;
    /// <summary>The most entries one file holds; a longer export has to be narrowed.</summary>
    public const int MaxExported = 50_000;

    /// <summary>The entries that match, newest first, a page at a time.</summary>
    /// <param name="before">The previous page's <c>next</c>.</param>
    [HttpGet]
    public async Task<ActionResult<AuditPageResponse>> List([FromQuery] AuditFilter filter, [FromQuery] long? before, CancellationToken ct)
    {
        if (Matching(filter) is not { } matching) return ValidationProblem(ModelState);
        var page = await matching.Where(e => before == null || e.Id < before)
            .OrderByDescending(e => e.Id).Take(PageSize + 1).ToListAsync(ct);
        var entries = page.Take(PageSize).Select(AuditEntryResponse.From).ToList();
        return Ok(new AuditPageResponse(entries, page.Count > PageSize ? entries[^1].Id : null,
            before is null ? await matching.CountAsync(ct) : null));
    }

    [HttpGet("options")]
    public async Task<ActionResult<AuditOptionsResponse>> Options(CancellationToken ct)
    {
        var people = await db.Users.AsNoTracking()
            .Select(u => new AuditPerson(u.Id, u.DisplayName ?? u.Email, u.Email, u.LeftAt != null)).ToListAsync(ct);
        return Ok(new AuditOptionsResponse(
            AuditText.Actions.Select(g => new AuditActionGroup(g.Group, g.Actions.Select(a => new AuditActionOption(a.Action, a.Text)).ToList())).ToList(),
            people.OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Email, StringComparer.Ordinal).ToList()));
    }

    /// <summary>All the entries that match, as an Excel workbook or CSV. The export is itself recorded, with its filters.</summary>
    /// <param name="format"><c>xlsx</c> (the default) or <c>csv</c>.</param>
    [HttpGet("export")]
    public async Task<IActionResult> Export([FromQuery] AuditFilter filter, [FromQuery] string? format, CancellationToken ct)
    {
        var kind = (format ?? "xlsx").Trim().ToLowerInvariant();
        if (kind is not ("xlsx" or "csv")) ModelState.AddModelError(nameof(format), "The format is xlsx or csv.");
        if (Matching(filter) is not { } matching || !ModelState.IsValid) return ValidationProblem(ModelState);

        var entries = await matching.OrderByDescending(e => e.Id).Take(MaxExported + 1).ToListAsync(ct);
        if (entries.Count > MaxExported)
            return Problem(statusCode: StatusCodes.Status400BadRequest, type: "audit-export-too-large",
                title: $"More than {MaxExported} entries match. Choose a shorter period.");

        db.Audit.Add(AuditActions.LogExported, targetType: AuditTargets.Log, changes: await DescribeAsync(filter, kind, entries.Count, ct));
        await db.SaveChangesAsync(ct);

        var zone = ZoneOf(filter)!;
        var sheet = new SheetData("Jurnal",
            [$"Data și ora ({zone.Id})", "Persoană", "Acțiune", "Rezultat", "Motiv", "Prin", "Obiect", "Modificări", "Adresă IP"],
            entries.Select(e => (IReadOnlyList<string?>)
            [
                TimeZoneInfo.ConvertTimeFromUtc(e.At, zone).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                AuditText.Actor(e), AuditText.Action(e.Action), AuditText.Result(e.Result), AuditText.Reason(e.Reason), AuditText.Via(e.Via),
                AuditText.Target(e), string.Join("; ", AuditTrail.ReadChanges(e.Changes).Select(AuditText.Line)), e.IpAddress
            ]).ToList());
        var name = $"jurnal-{TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone):yyyy-MM-dd}.{kind}";
        return kind == "csv"
            ? File(Spreadsheet.Csv(sheet), Spreadsheet.CsvType, name)
            : File(Spreadsheet.Xlsx([sheet]), Spreadsheet.XlsxType, name);
    }

    /// <summary>The entries a filter lets through, or null, with the reason in the model state, when it is not valid.</summary>
    private IQueryable<AuditEntry>? Matching(AuditFilter filter)
    {
        if (filter.Action is not null && !AuditText.IsAction(filter.Action))
            ModelState.AddModelError(nameof(filter.Action), "Unknown action.");
        if (ZoneOf(filter) is not { } zone)
        {
            ModelState.AddModelError(nameof(filter.TimeZone), "Unknown time zone.");
            return null;
        }
        if (!ModelState.IsValid) return null;

        var entries = db.AuditEntries.AsNoTracking();
        if (filter.Person is { } person) entries = entries.Where(e => e.ActorId == person || e.TargetId == person);
        if (filter.Action is { } action) entries = entries.Where(e => e.Action == action);
        if (filter.Result is { } result)
        {
            var succeeded = result == "succeeded";
            entries = entries.Where(e => e.Result == AuditResult.Succeeded == succeeded);
        }
        if (filter.From is { } from)
        {
            var start = StartOf(from, zone);
            entries = entries.Where(e => e.At >= start);
        }
        // The last calendar day has no day after it, and nothing after it to leave out.
        if (filter.To is { } to && to < DateOnly.MaxValue)
        {
            var end = StartOf(to.AddDays(1), zone);
            entries = entries.Where(e => e.At < end);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{Like.Exactly(Like.Fold(filter.Search.Trim()).ToLowerInvariant())}%";
            entries = entries.Where(e => EF.Functions.Like(e.SearchText, pattern, "\\"));
        }
        return entries;
    }

    private static TimeZoneInfo? ZoneOf(AuditFilter filter) =>
        string.IsNullOrWhiteSpace(filter.TimeZone) ? TimeZoneInfo.Utc
            : TimeZoneInfo.TryFindSystemTimeZoneById(filter.TimeZone, out var zone) ? zone : null;

    private static DateTime StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // The very first days would fall before the calendar starts.
        if (day.Year < 2) return DateTime.SpecifyKind(midnight, DateTimeKind.Utc);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).UtcDateTime;
    }

    private async Task<List<AuditChange>> DescribeAsync(AuditFilter filter, string format, int rows, CancellationToken ct)
    {
        var said = new List<AuditChange> { new("format", To: format), new("rows", To: rows.ToString(CultureInfo.InvariantCulture)) };
        void Say(string field, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) said.Add(new AuditChange(field, To: value));
        }
        if (filter.Person is { } id)
        {
            var person = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
            Say("filter.person", person is null ? id.ToString() : AuditTrail.NameOf(person));
        }
        Say("filter.action", filter.Action);
        Say("filter.result", filter.Result is null ? null : filter.Result == "succeeded" ? "Reușite" : "Nereușite");
        Say("filter.from", filter.From?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        Say("filter.to", filter.To?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture));
        Say("filter.search", filter.Search?.Trim());
        return said;
    }
}
