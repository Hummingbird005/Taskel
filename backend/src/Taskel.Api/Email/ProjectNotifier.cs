using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Email;

/// <summary>
/// A project's emails (idea f): to whoever joins it, and once a week to its lead, what was done, what is late and what
/// comes next. Both follow the notification settings: none when they are off or nobody configured a mail server, and
/// none for someone who turned their notifications off.
/// </summary>
public class ProjectNotifier(TaskelDbContext db, NotificationQueue queue, IntegrationSettings settings, ILogger<ProjectNotifier> logger)
{
    internal static readonly CultureInfo Romanian = CultureInfo.GetCultureInfo("ro-RO");
    /// <summary>Romania's time: the week starts on Monday morning there.</summary>
    public static readonly TimeZoneInfo Zone = FindZone();
    /// <summary>The local hour on Monday from which the week's summaries go out.</summary>
    public const int DigestHour = 8;
    /// <summary>How many tasks each part of a summary lists; the rest are counted.</summary>
    public const int ListedPerPart = 8;

    internal const string Footer =
        "Primești acest email pentru că ai un cont în Taskel. Poți opri notificările din Taskel, la Integrări → Notificări pe email.";
    private const string WeeklyFooter =
        "Primești acest rezumat în fiecare luni pentru că ești responsabilul proiectului. Poți opri notificările din Taskel, la Integrări → Notificări pe email.";

    /// <summary>
    /// Tells the people who just joined a project, by name, as its lead or through one of its groups. Never the person
    /// who added them. Never throws: an email must not undo the change.
    /// </summary>
    public async Task JoinedAsync(Guid projectId, IEnumerable<Guid> joined, Guid actorId, CancellationToken ct = default)
    {
        // The action is done: whoever closes the page now must not cost the others their email.
        ct = CancellationToken.None;
        try
        {
            var ids = joined.Where(id => id != actorId).ToHashSet();
            if (ids.Count == 0 || !settings.Notifications.Enabled || !settings.Smtp.IsConfigured) return;
            var project = await db.Projects.AsNoTracking().Include(p => p.Lead).FirstOrDefaultAsync(p => p.Id == projectId, ct);
            var actor = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actorId, ct);
            if (project is null || actor is null) return;
            var recipients = await db.Users.AsNoTracking()
                .Where(u => ids.Contains(u.Id) && u.LeftAt == null && u.EmailNotifications).ToListAsync(ct);
            var members = await db.ProjectMembers.Where(m => m.ProjectId == projectId && ids.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(ct);
            var throughGroups = await (from pg in db.ProjectGroups
                                       join gm in db.GroupMembers on pg.GroupId equals gm.GroupId
                                       join g in db.Groups on pg.GroupId equals g.Id
                                       where pg.ProjectId == projectId && ids.Contains(gm.UserId)
                                       select new { gm.UserId, g.Name }).ToListAsync(ct);
            foreach (var recipient in recipients)
            {
                var how = project.LeadId == recipient.Id ? JoinedAs.Lead
                    : members.Contains(recipient.Id) ? JoinedAs.Member
                    : JoinedAs.Group;
                var group = throughGroups.Where(g => g.UserId == recipient.Id).Select(g => g.Name).Order().FirstOrDefault();
                await queue.AddAsync(db, new Notice(recipient.Id,
                    ComposeJoined(project, recipient, actor, how, group, settings.Notifications.PublicUrl), ProjectId: project.Id));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Preparing the notifications for project {ProjectId} failed", projectId);
        }
    }

    public enum JoinedAs { Lead, Member, Group }

    public static EmailMessage ComposeJoined(Project project, User recipient, User actor, JoinedAs how, string? group, string? publicUrl)
    {
        var actorName = NameOf(actor);
        var what = how switch
        {
            JoinedAs.Lead => $"te-a făcut responsabilul proiectului „{project.Name}”.",
            JoinedAs.Group when group is not null => $"a adăugat grupul {group} în proiectul „{project.Name}”; faci parte din el.",
            _ => $"te-a adăugat în proiectul „{project.Name}”."
        };
        var facts = new List<string>();
        if (project.Lead is { } lead && how != JoinedAs.Lead) facts.Add($"Responsabil: {NameOf(lead)}");
        if (Period(project) is { } period) facts.Add(period);
        var link = LinkTo(project.Id, publicUrl);
        var after = how == JoinedAs.Lead
            ? "Vezi toate task-urile proiectului și încărcarea pe fiecare om; o dată pe săptămână primești un rezumat al lui."
            : "Vezi toate task-urile proiectului, iar task-urile lui pot ajunge acum și la tine.";

        var text = new StringBuilder();
        text.Append("Bună, ").Append(NameOf(recipient)).Append(",\n\n").Append(actorName).Append(' ').Append(what).Append("\n\n");
        foreach (var fact in facts) text.Append(fact).Append('\n');
        if (!string.IsNullOrWhiteSpace(project.Description)) text.Append('\n').Append(project.Description.Trim()).Append('\n');
        text.Append('\n').Append(after).Append('\n');
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(Footer).Append('\n');

        var body = new StringBuilder();
        body.Append(Hello(recipient, actorName, what))
            .Append(Title(project.Name));
        if (facts.Count > 0)
            body.Append("<p style=\"margin:0 0 18px;line-height:2.3\">").Append(string.Join(" ", facts.Select(f => SoftMail.Pill(f)))).Append("</p>");
        if (!string.IsNullOrWhiteSpace(project.Description))
        {
            body.Append("<div style=\"margin:0 0 18px;padding:14px 18px;border-radius:18px;background:#e9e8e3;").Append(SoftMail.Inset)
                .Append(";font-size:14px;line-height:1.55\">").Append(SoftMail.Lines(project.Description)).Append("</div>");
        }
        body.Append(Paragraph(after));
        var html = Frame(how == JoinedAs.Lead ? "Responsabil" : "Proiect nou", body.ToString(), link, "Deschide proiectul");
        var subject = how == JoinedAs.Lead ? $"Ești responsabilul proiectului {project.Name}" : $"Faci parte din proiectul {project.Name}";
        return new EmailMessage(recipient.Email, subject, text.ToString(), html);
    }

    /// <summary>
    /// Sends the week's summaries that are due: from Monday morning, once a week, to the lead of each active project
    /// that has something to tell. Returns how many were queued. Never throws for one project.
    /// </summary>
    public async Task<int> SendWeeklyAsync(DateTime utcNow, CancellationToken ct = default)
    {
        if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured) return 0;
        var weekStart = WeekStart(utcNow);
        if (weekStart > utcNow) return 0;
        var due = await db.Projects
            .Where(p => p.Status == ProjectStatus.Active && p.LeadId != null && p.CreatedAt < weekStart
                        && (p.LastDigestAt == null || p.LastDigestAt < weekStart))
            .Include(p => p.Lead)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var project in due)
        {
            try
            {
                // Together, so a summary is neither lost nor sent twice.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var queued = false;
                var lead = project.Lead;
                if (lead is not null && lead.LeftAt is null && lead.EmailNotifications
                    && await DigestAsync(project, utcNow, ct) is { } digest
                    && ComposeWeekly(project, lead, digest, settings.Notifications.PublicUrl) is { } message)
                {
                    await queue.AddAsync(db, new Notice(lead.Id, message, ProjectId: project.Id));
                    queued = true;
                }
                // Marked as done for the week even with nothing to tell, so it is not looked at again until next Monday.
                project.LastDigestAt = utcNow;
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                if (!queued) continue;
                sent++;
                queue.Wake();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The weekly summary of project {ProjectId} failed", project.Id);
                // Not marked as done by the next project's save.
                db.Entry(project).State = EntityState.Detached;
            }
        }
        return sent;
    }

    /// <summary>The Monday, at <see cref="DigestHour"/> in Romania, that starts the week of <paramref name="utcNow"/>, in UTC.</summary>
    public static DateTime WeekStart(DateTime utcNow)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), Zone);
        var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7)).AddHours(DigestHour);
        if (monday > local) monday = monday.AddDays(-7);
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday, DateTimeKind.Unspecified), Zone);
    }

    /// <summary>A task in a summary: its title, who has it and its date.</summary>
    public record DigestTask(string Title, string? Holder, DateOnly? Date);

    /// <summary>A milestone in a summary: late, or due in the coming week.</summary>
    public record DigestMilestone(string Name, DateOnly? DueDate, bool Late, int Open);

    /// <summary>What a week's summary says; null parts are empty.</summary>
    public record Digest(int Completed, IReadOnlyList<DigestTask> CompletedTasks, int Overdue, IReadOnlyList<DigestTask> OverdueTasks,
        int Coming, IReadOnlyList<DigestTask> ComingTasks, IReadOnlyList<DigestMilestone> Milestones)
    {
        public bool IsEmpty => Completed == 0 && Overdue == 0 && Coming == 0 && Milestones.Count == 0;
    }

    /// <summary>The week of a project: completed in the last seven days, late, due in the next seven; null when nothing.</summary>
    public async Task<Digest?> DigestAsync(Project project, DateTime utcNow, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), Zone));
        var weekAgo = utcNow.AddDays(-7);
        var nextWeek = today.AddDays(7);
        var tasks = await db.Tasks.AsNoTracking()
            .Include(t => t.Owner).Include(t => t.Assignee).Include(t => t.Group)
            .Where(t => t.ProjectId == project.Id
                        && ((t.IsCompleted && t.CompletedAt >= weekAgo) || (!t.IsCompleted && t.DueDate != null && t.DueDate < nextWeek)))
            .ToListAsync(ct);
        static string? Holder(TaskItem t) => t.Assignee is { } a ? NameOf(a) : t.Group is { } g ? $"grupul {g.Name}" : t.Owner is { } o ? NameOf(o) : null;
        List<DigestTask> Top(IEnumerable<TaskItem> part, Func<TaskItem, DateOnly?> date) =>
            [.. part.Take(ListedPerPart).Select(t => new DigestTask(t.Title, Holder(t), date(t)))];

        var completed = tasks.Where(t => t.IsCompleted).OrderByDescending(t => t.CompletedAt).ToList();
        var overdue = tasks.Where(t => !t.IsCompleted && t.DueDate < today).OrderBy(t => t.DueDate).ToList();
        var coming = tasks.Where(t => !t.IsCompleted && t.DueDate >= today).OrderBy(t => t.DueDate).ToList();

        var milestones = await db.ProjectMilestones.AsNoTracking()
            .Where(m => m.ProjectId == project.Id && m.DueDate != null && m.DueDate < nextWeek).ToListAsync(ct);
        var open = await db.Tasks.Where(t => t.ProjectId == project.Id && t.MilestoneId != null && !t.IsCompleted)
            .GroupBy(t => t.MilestoneId).Select(g => new { Id = g.Key!.Value, Count = g.Count() }).ToDictionaryAsync(g => g.Id, g => g.Count, ct);
        var shown = milestones
            .Select(m => new DigestMilestone(m.Name, m.DueDate, m.DueDate < today && open.GetValueOrDefault(m.Id) > 0, open.GetValueOrDefault(m.Id)))
            // A milestone already behind with nothing open is done: not news.
            .Where(m => m.Late || m.DueDate >= today)
            .OrderBy(m => m.DueDate).ToList();

        var digest = new Digest(completed.Count, Top(completed, t => t.CompletedAt is { } c ? DateOnly.FromDateTime(c) : null),
            overdue.Count, Top(overdue, t => t.DueDate), coming.Count, Top(coming, t => t.DueDate), shown);
        return digest.IsEmpty ? null : digest;
    }

    public static EmailMessage ComposeWeekly(Project project, User lead, Digest digest, string? publicUrl)
    {
        var link = LinkTo(project.Id, publicUrl);
        var summary = new List<string>();
        if (digest.Completed > 0) summary.Add($"{Count(digest.Completed, "task finalizat", "task-uri finalizate")} în ultima săptămână");
        if (digest.Overdue > 0) summary.Add(Count(digest.Overdue, "task întârziat", "task-uri întârziate"));
        if (digest.Coming > 0) summary.Add($"{Count(digest.Coming, "task", "task-uri")} cu termen în următoarele 7 zile");
        var late = digest.Milestones.Count(m => m.Late);
        if (late > 0) summary.Add(Count(late, "etapă întârziată", "etape întârziate"));
        var line = summary.Count > 0 ? Sentence(string.Join(", ", summary)) + "." : "Etapele săptămânii următoare.";

        var parts = new List<(string Title, int Count, IReadOnlyList<DigestTask> Tasks, SoftMail.Tone Tone, string DateLabel)>
        {
            ("Întârziate", digest.Overdue, digest.OverdueTasks, SoftMail.Tone.Alert, "termen"),
            ("Urmează în 7 zile", digest.Coming, digest.ComingTasks, SoftMail.Tone.Plain, "termen"),
            ("Finalizate în ultima săptămână", digest.Completed, digest.CompletedTasks, SoftMail.Tone.Done, "finalizat"),
        };

        var text = new StringBuilder();
        text.Append("Bună, ").Append(NameOf(lead)).Append(",\n\nSăptămâna în proiectul „").Append(project.Name).Append("”: ").Append(line).Append('\n');
        if (digest.Milestones.Count > 0)
        {
            text.Append("\nEtape\n");
            foreach (var m in digest.Milestones) text.Append("- ").Append(MilestoneLine(m)).Append('\n');
        }
        foreach (var part in parts.Where(p => p.Count > 0))
        {
            text.Append('\n').Append(part.Title).Append(" (").Append(part.Count).Append(")\n");
            foreach (var task in part.Tasks) text.Append("- ").Append(TaskLine(task, part.DateLabel)).Append('\n');
            if (part.Count > part.Tasks.Count) text.Append("- și încă ").Append(part.Count - part.Tasks.Count).Append('\n');
        }
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(WeeklyFooter).Append('\n');

        static string E(string s) => SoftMail.E(s);
        var body = new StringBuilder();
        body.Append(Hello(lead, null, "Iată săptămâna în proiectul tău.")).Append(Title(project.Name)).Append(Paragraph(line));
        if (digest.Milestones.Count > 0)
        {
            body.Append(Heading("Etape"));
            body.Append("<p style=\"margin:0 0 16px;line-height:2.3\">")
                .Append(string.Join(" ", digest.Milestones.Select(m => SoftMail.Pill(MilestoneLine(m), m.Late ? SoftMail.Tone.Alert : SoftMail.Tone.Plain))))
                .Append("</p>");
        }
        foreach (var part in parts.Where(p => p.Count > 0))
        {
            body.Append(Heading($"{part.Title} · {part.Count}"));
            body.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 16px\">");
            foreach (var task in part.Tasks)
            {
                body.Append("<tr><td style=\"padding:7px 0;border-bottom:1px solid rgba(28,28,30,.07);font-size:14px;line-height:1.4\">")
                    .Append(E(task.Title));
                if (task.Holder is not null)
                    body.Append("<br><span style=\"font-size:12.5px;color:").Append(SoftMail.Muted).Append("\">").Append(E(task.Holder)).Append("</span>");
                body.Append("</td><td align=\"right\" valign=\"top\" style=\"padding:7px 0 7px 12px;border-bottom:1px solid rgba(28,28,30,.07);white-space:nowrap\">");
                if (task.Date is { } date) body.Append(SoftMail.Pill(Date(date), part.Tone, small: true));
                body.Append("</td></tr>");
            }
            if (part.Count > part.Tasks.Count)
            {
                body.Append("<tr><td colspan=\"2\" style=\"padding:7px 0;font-size:13px;color:").Append(SoftMail.Muted).Append("\">și încă ")
                    .Append(part.Count - part.Tasks.Count).Append("</td></tr>");
            }
            body.Append("</table>");
        }
        var html = Frame("Săptămâna proiectului", body.ToString(), link, "Deschide proiectul", WeeklyFooter);
        return new EmailMessage(lead.Email, $"Săptămâna în proiectul {project.Name}", text.ToString(), html);
    }

    private static string TaskLine(DigestTask task, string dateLabel) =>
        task.Title + (task.Holder is null ? "" : $" · {task.Holder}") + (task.Date is { } d ? $" · {dateLabel} {Date(d)}" : "");

    private static string MilestoneLine(DigestMilestone m) =>
        m.Name + (m.DueDate is { } d ? $" · {Date(d)}" : "")
        + (m.Late ? $" · întârziată, {Count(m.Open, "task deschis", "task-uri deschise")}" : m.Open > 0 ? $" · {Count(m.Open, "task deschis", "task-uri deschise")}" : "");

    /// <summary>"un task întârziat", "3 task-uri întârziate"; Romanian puts "de" from twenty on.</summary>
    private static string Count(int n, string one, string many)
    {
        if (n == 1) return (one.StartsWith("etapă") ? "o " : "un ") + one;
        return n % 100 is 0 or >= 20 ? $"{n} de {many}" : $"{n} {many}";
    }

    private static string Sentence(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Romanian) + text[1..];

    private static string? Period(Project project) => (project.StartDate, project.EndDate) switch
    {
        ({ } s, { } e) => $"{Date(s)} – {Date(e)}",
        (null, { } e) => $"Până pe {Date(e)}",
        ({ } s, null) => $"Din {Date(s)}",
        _ => null
    };

    public static string? LinkTo(Guid projectId, string? publicUrl)
    {
        var url = publicUrl?.Trim().TrimEnd('/');
        return string.IsNullOrEmpty(url) ? null : $"{url}/?project={projectId}";
    }

    private static string Date(DateOnly date) => date.ToString("d MMM yyyy", Romanian);

    internal static string NameOf(User user) => string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email : user.DisplayName;

    private static string Hello(User recipient, string? actorName, string what) =>
        $"<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:{SoftMail.Muted}\">Bună, {SoftMail.E(NameOf(recipient))}. "
        + (actorName is null ? "" : $"<b style=\"color:{SoftMail.Ink};font-weight:600\">{SoftMail.E(actorName)}</b> ")
        + $"{SoftMail.E(what)}</p>";

    internal static string Title(string text) =>
        $"<h1 style=\"margin:0 0 14px;font-size:22px;line-height:1.3;font-weight:700;letter-spacing:-.01em\">{SoftMail.E(text)}</h1>";

    private static string Heading(string text) =>
        $"<h2 style=\"margin:6px 0 4px;font-size:12px;font-weight:700;letter-spacing:.05em;text-transform:uppercase;color:{SoftMail.Muted}\">{SoftMail.E(text)}</h2>";

    internal static string Paragraph(string text) =>
        $"<p style=\"margin:0 0 18px;font-size:14px;line-height:1.55\">{SoftMail.E(text)}</p>";

    /// <summary>The Soft card around an email's body: logo and a pill on top, a coral button, the footer.</summary>
    internal static string Frame(string label, string body, string? link, string button, string footer = Footer)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><body style=\"margin:0;padding:32px 14px;background:").Append(SoftMail.Cream).Append(';')
            .Append(SoftMail.Font).Append(";color:").Append(SoftMail.Ink).Append("\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;background:").Append(SoftMail.Cream)
            .Append(";border:1px solid ").Append(SoftMail.Edge).Append(";border-radius:28px;").Append(SoftMail.Raised).Append("\">")
            .Append("<tr><td style=\"padding:22px 26px 4px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>")
            .Append("<td style=\"font-size:15px;font-weight:700\">").Append(SoftMail.Logo())
            .Append("<span style=\"vertical-align:middle;margin-left:9px\">Taskel</span></td>")
            .Append("<td align=\"right\">").Append(SoftMail.Pill(label, SoftMail.Tone.Accent)).Append("</td></tr></table></td></tr>")
            .Append("<tr><td style=\"padding:18px 26px 6px\">").Append(body);
        if (link is not null)
        {
            html.Append("<p style=\"margin:6px 0 24px\"><a href=\"").Append(SoftMail.E(link))
                .Append("\" style=\"display:inline-block;padding:12px 24px;border-radius:9999px;background:").Append(SoftMail.Coral)
                .Append(";color:").Append(SoftMail.Ink).Append(";font-weight:700;font-size:14.5px;text-decoration:none;").Append(SoftMail.RaisedSm)
                .Append("\">").Append(SoftMail.E(button)).Append("</a></p>");
        }
        html.Append("</td></tr><tr><td style=\"padding:14px 26px 22px;border-top:1px solid rgba(28,28,30,.08);color:").Append(SoftMail.Faint)
            .Append(";font-size:12px;line-height:1.55\">").Append(SoftMail.E(footer)).Append("</td></tr></table></td></tr></table></body></html>");
        return html.ToString();
    }

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}

/// <summary>Checks every quarter of an hour whether the week's project summaries are due, and sends them.</summary>
public class ProjectDigestScheduler(IServiceScopeFactory scopes, ILogger<ProjectDigestScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sent = await scope.ServiceProvider.GetRequiredService<ProjectNotifier>().SendWeeklyAsync(DateTime.UtcNow, stoppingToken);
                if (sent > 0) logger.LogInformation("Queued {Count} weekly project summaries", sent);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The weekly project summaries could not be prepared");
            }
        }
    }
}
