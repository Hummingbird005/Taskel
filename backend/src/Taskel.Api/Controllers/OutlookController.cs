using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>
/// What the Outlook macro needs that the interface gets elsewhere, in a form VBA reads without a JSON
/// parser: one line per entry, fields separated by tabs.
/// </summary>
[ApiController]
[Authorize]
[Route("api/outlook")]
public class OutlookController(TaskelDbContext db, IntegrationSettings settings, Absences absences) : ControllerBase
{
    /// <summary>
    /// The Outlook add-in's manifest, pointing at this Taskel: an administrator downloads it and deploys it, or a
    /// user adds it from a file. Anonymous, as it holds nothing but addresses. The addresses come from the public
    /// address set for emails, otherwise from the address this request came to.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("manifest.xml")]
    public ContentResult Manifest()
    {
        Response.Headers.ContentDisposition = "attachment; filename=\"taskel-outlook.xml\"";
        return Content(OutlookManifest.For(PublicAddress.Of(Request, settings)), "application/xml", Encoding.UTF8);
    }

    /// <summary>
    /// Who an email can be given to: every person, then every group, as
    /// <c>person|group TAB value TAB name TAB detail</c>, where value is what
    /// <c>from-email/distribute</c> takes as a recipient. The caller's own line says so in its detail.
    /// Someone on leave has one more field, saying until when and where the task goes; the detail stays as it was, as
    /// the macro reads the address from it.
    /// </summary>
    [HttpGet("recipients")]
    public async Task<ContentResult> Recipients(CancellationToken ct)
    {
        var me = User.GetUserId();
        var today = Absences.Today();
        // Few people are away at once; for each, what happens to an email given to them now.
        var away = new Dictionary<Guid, string>();
        foreach (var id in await db.Users.Where(u => u.LeftAt == null && u.AwayFrom <= today && u.AwayUntil >= today).Select(u => u.Id).ToListAsync(ct))
            if (await absences.OutcomeAsync(id, me, null, ct) is { } outcome) away[id] = AwayText(outcome);
        var people = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null)
            .Select(u => new { u.Id, u.Email, u.DisplayName })
            .ToListAsync(ct);
        var groups = await db.Groups.AsNoTracking()
            .Select(g => new { g.Id, g.Name, Members = g.Members.Count })
            .ToListAsync(ct);

        var text = new StringBuilder();
        foreach (var person in people
                     .Select(p => new { p.Id, p.Email, Name = string.IsNullOrWhiteSpace(p.DisplayName) ? p.Email : p.DisplayName })
                     .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Line(text, "person", person.Id.ToString(), person.Name, person.Id == me ? $"{person.Email} (eu)" : person.Email,
                away.GetValueOrDefault(person.Id));
        }
        foreach (var group in groups.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Line(text, "group", $"group:{group.Id}", group.Name, group.Members == 1 ? "grup, 1 membru" : $"grup, {group.Members} membri");
        }
        return Content(text.ToString(), "text/plain", Encoding.UTF8);
    }

    private static string AwayText(AbsenceOutcome outcome) =>
        $"în concediu până pe {outcome.Away.AwayUntil:dd.MM.yyyy}, "
        + (outcome.GoesTo is { } substitute ? $"ajunge la {substitute.DisplayName ?? substitute.Email}" : "task-ul îl așteaptă");

    private static void Line(StringBuilder text, string kind, string value, string name, string detail, string? away = null) =>
        text.Append(kind).Append('\t').Append(value).Append('\t').Append(Clean(name)).Append('\t').Append(Clean(detail))
            .Append(away is null ? "" : '\t' + Clean(away)).Append('\n');

    /// <summary>Names are single-line already; a tab or line break would still break the format, so none gets through.</summary>
    private static string Clean(string value) =>
        value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
