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
    public async Task ChosenAsync(User away, User substitute)
    {
        try
        {
            if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured || !substitute.EmailNotifications) return;
            await queue.AddAsync(db, new Notice(substitute.Id, Compose(away, substitute, settings.Notifications.PublicUrl)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The email to the substitute of {UserId} failed", away.Id);
        }
    }

    public static EmailMessage Compose(User away, User substitute, string? publicUrl)
    {
        var who = ProjectNotifier.NameOf(away);
        var name = ProjectNotifier.NameOf(substitute);
        var period = Period(away.AwayFrom!.Value, away.AwayUntil!.Value);
        var what = $"{who} te-a ales înlocuitor pe durata concediului: {period}.";
        const string after = "Task-urile noi care i se dau în această perioadă ajung direct la tine și rămân la tine și după întoarcere. "
                             + "Pentru fiecare primești un email, ca până acum, dacă ai notificările pornite. "
                             + "La celelalte task-uri ale acestei persoane nu ai acces.";
        const string cannot = "Dacă nu poți, vorbește cu această persoană: poate alege pe altcineva.";
        var url = publicUrl?.Trim().TrimEnd('/');
        var link = string.IsNullOrEmpty(url) ? null : $"{url}/?view=absence";

        var text = new StringBuilder();
        text.Append("Bună, ").Append(name).Append(",\n\n").Append(what).Append(' ').Append(after).Append("\n\n").Append(cannot).Append('\n');
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(ProjectNotifier.Footer).Append('\n');

        var body = $"<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:{SoftMail.Muted}\">Bună, {SoftMail.E(name)}. {SoftMail.E(what)}</p>"
                   + ProjectNotifier.Title($"Înlocuitor pentru {who}")
                   + ProjectNotifier.Paragraph(after) + ProjectNotifier.Paragraph(cannot);
        var html = ProjectNotifier.Frame("Concediu", body, link, "Deschide Concediu");
        return new EmailMessage(substitute.Email, $"Înlocuitor pentru {who}: {period}", text.ToString(), html);
    }

    /// <summary>"12 ianuarie 2027", or "de pe 12 ianuarie 2027 până pe 20 ianuarie 2027".</summary>
    public static string Period(DateOnly from, DateOnly until) => from == until
        ? Day(from)
        : $"de pe {Day(from)} până pe {Day(until)}";

    public static string Day(DateOnly day) => day.ToString("d MMMM yyyy", ProjectNotifier.Romanian);
}
