using System.Text;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Email;

/// <summary>
/// Tells someone that a colleague chose them as their substitute. Follows the notification settings, as every email to
/// people does.
/// </summary>
public class AbsenceNotifier(TaskelDbContext db, NotificationQueue queue, IntegrationSettings settings, ILogger<AbsenceNotifier> logger)
{
    /// <summary>Queues the email. Never throws: the leave is set, whether or not the email can be prepared.</summary>
    /// <param name="manager">Who chose them, when it was not the person going on leave.</param>
    public Task ChosenAsync(User away, User substitute, User? manager = null) =>
        SendAsync(substitute, url => Compose(away, substitute, url, manager));

    /// <summary>Tells someone that their manager set, changed or (<paramref name="ended"/>) ended their leave.</summary>
    public Task ChangedByManagerAsync(User away, User manager, bool ended) =>
        SendAsync(away, url => ComposeChanged(away, manager, ended, url));

    /// <summary>Tells the substitute, in one email, which tasks they take over.</summary>
    public Task HandedOverAsync(User away, User substitute, IReadOnlyList<string> titles) =>
        SendAsync(substitute, url => ComposeHandover(away, substitute, titles, url));

    private async Task SendAsync(User to, Func<string?, EmailMessage> compose)
    {
        try
        {
            if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured || !to.EmailNotifications) return;
            await queue.AddAsync(db, new Notice(to.Id, compose(settings.Notifications.PublicUrl)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The email about a leave to {UserId} failed", to.Id);
        }
    }

    public static EmailMessage Compose(User away, User substitute, string? publicUrl, User? manager = null)
    {
        var who = ProjectNotifier.NameOf(away);
        var name = ProjectNotifier.NameOf(substitute);
        var period = Period(away.AwayFrom!.Value, away.AwayUntil!.Value);
        var what = manager is null
            ? $"{who} te-a ales înlocuitor pe durata concediului: {period}."
            : $"{ProjectNotifier.NameOf(manager)} te-a ales înlocuitor pentru {who}, pe durata concediului: {period}.";
        const string after = "Task-urile noi care i se dau în această perioadă ajung direct la tine și rămân la tine și după întoarcere. "
                             + "Pentru fiecare primești un email, ca până acum, dacă ai notificările pornite. "
                             + "La celelalte task-uri ale acestei persoane nu ai acces.";
        var cannot = manager is null
            ? "Dacă nu poți, vorbește cu această persoană: poate alege pe altcineva."
            : $"Dacă nu poți, vorbește cu {ProjectNotifier.NameOf(manager)}: poate alege pe altcineva.";
        return Build(substitute, name, what, $"Înlocuitor pentru {who}", [after, cannot], $"Înlocuitor pentru {who}: {period}",
            publicUrl, "absence", "Deschide Concediu");
    }

    public static EmailMessage ComposeChanged(User away, User manager, bool ended, string? publicUrl)
    {
        var by = ProjectNotifier.NameOf(manager);
        if (ended)
        {
            return Build(away, ProjectNotifier.NameOf(away), $"{by} ți-a încheiat concediul în Taskel.", "Concediu încheiat",
                ["Task-urile noi ajung din nou la tine. Cele ajunse la înlocuitor rămân la el; le vezi în Taskel, la Concediu."],
                "Concediul tău a fost încheiat în Taskel", publicUrl, "absence", "Deschide Concediu");
        }
        var period = Period(away.AwayFrom!.Value, away.AwayUntil!.Value);
        var goes = away.Substitute is { } substitute
            ? $"Task-urile noi care ți se dau în această perioadă ajung la {ProjectNotifier.NameOf(substitute)}."
            : "Nu ai înlocuitor, deci task-urile noi rămân la tine.";
        return Build(away, ProjectNotifier.NameOf(away), $"{by} ți-a setat concediul în Taskel: {period}.", "Concediul tău",
            [goes, "Dacă ceva nu e corect, poți schimba perioada și înlocuitorul în Taskel, la Concediu."],
            $"Concediul tău în Taskel: {period}", publicUrl, "absence", "Deschide Concediu");
    }

    public static EmailMessage ComposeHandover(User away, User substitute, IReadOnlyList<string> titles, string? publicUrl)
    {
        var who = ProjectNotifier.NameOf(away);
        var count = titles.Count == 1 ? "un task" : titles.Count % 100 is >= 1 and <= 19 ? $"{titles.Count} task-uri" : $"{titles.Count} de task-uri";
        var lines = titles.Take(ProjectNotifier.ListedPerPart).Select(t => $"• {t}").ToList();
        if (titles.Count > lines.Count) lines.Add($"… și încă {titles.Count - lines.Count}");
        return Build(substitute, ProjectNotifier.NameOf(substitute), $"{who} ți-a predat {count}, pentru perioada concediului.",
            $"{who} ți-a predat {count}", [.. lines, "Le găsești în Taskel, printre task-urile tale."],
            $"{who} ți-a predat {count}", publicUrl, null, "Deschide Taskel");
    }

    private static EmailMessage Build(User to, string name, string what, string title, IReadOnlyList<string> paragraphs, string subject,
        string? publicUrl, string? view, string button)
    {
        var url = publicUrl?.Trim().TrimEnd('/');
        var link = string.IsNullOrEmpty(url) ? null : view is null ? url : $"{url}/?view={view}";

        var text = new StringBuilder();
        text.Append("Bună, ").Append(name).Append(",\n\n").Append(what).Append("\n\n").AppendJoin("\n", paragraphs).Append('\n');
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(ProjectNotifier.Footer).Append('\n');

        var body = $"<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:{SoftMail.Muted}\">Bună, {SoftMail.E(name)}. {SoftMail.E(what)}</p>"
                   + ProjectNotifier.Title(title) + string.Concat(paragraphs.Select(ProjectNotifier.Paragraph));
        return new EmailMessage(to.Email, subject, text.ToString(), ProjectNotifier.Frame("Concediu", body, link, button));
    }

    /// <summary>"12 ianuarie 2027", or "de pe 12 ianuarie 2027 până pe 20 ianuarie 2027".</summary>
    public static string Period(DateOnly from, DateOnly until) => from == until
        ? Day(from)
        : $"de pe {Day(from)} până pe {Day(until)}";

    public static string Day(DateOnly day) => day.ToString("d MMMM yyyy", ProjectNotifier.Romanian);
}
