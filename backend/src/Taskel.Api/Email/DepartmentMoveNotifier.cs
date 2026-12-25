using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Integrations;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Email;

/// <summary>
/// Tells the managers of a department that someone left it with open tasks: they now wait in <b>Echipă → De
/// realocat</b>. For a department without a manager the administrators are told, who have the same list in
/// <b>Administrare</b>.
/// </summary>
public class DepartmentMoveNotifier(
    NotificationQueue queue, IntegrationSettings settings, IOptions<AuthOptions> authOptions, ILogger<DepartmentMoveNotifier> logger)
{
    /// <summary>Never throws: an email must not undo the move.</summary>
    public async Task MovedAsync(TaskelDbContext db, IReadOnlyList<DepartmentMove> moves, CancellationToken ct = default)
    {
        // The action is done: whoever closes the page now must not cost the others their email.
        ct = CancellationToken.None;
        try
        {
            if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured) return;
            foreach (var move in moves.Where(m => m.Waiting + m.Created > 0))
            {
                var person = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == move.UserId, ct);
                if (person is null) continue;
                foreach (var recipient in await RecipientsAsync(db, move, ct))
                {
                    await queue.AddAsync(db, new Notice(recipient.Id, Compose(person, recipient, move, settings.Notifications.PublicUrl)));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Preparing the department move notifications failed");
        }
    }

    /// <summary>The managers of the department left, else the administrators; never the person who moved.</summary>
    public async Task<List<User>> RecipientsAsync(TaskelDbContext db, DepartmentMove move, CancellationToken ct)
    {
        var managers = await db.Users.AsNoTracking()
            .Where(u => u.Id != move.UserId && u.LeftAt == null && u.Role == UserRole.Manager && move.From != ""
                        && Like.Lower(u.Department) == Like.Lower(move.From))
            .ToListAsync(ct);
        var auth = authOptions.Value;
        if (managers.Count > 0) return [.. managers.Where(u => u.EmailNotifications)];
        var emails = auth.AdminEmails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim().ToLowerInvariant()).ToList();
        var admins = await db.Users.AsNoTracking()
            .Where(u => u.Id != move.UserId && u.LeftAt == null && (u.IsAdmin || emails.Contains(u.Email.ToLower())))
            .ToListAsync(ct);
        return [.. admins.Where(u => u.EmailNotifications && auth.IsAdmin(u))];
    }

    /// <summary>Whether they are told as a manager of the department left; otherwise as an administrator.</summary>
    private static bool Manages(User recipient, string department) =>
        recipient.Role == UserRole.Manager && department.Length > 0 && TeamTasks.SameDepartment(recipient.Department, department);

    public static EmailMessage Compose(User person, User recipient, DepartmentMove move, string? publicUrl)
    {
        var name = person.DisplayName ?? person.Email;
        var where = move.Left ? "a plecat din organizație"
            : move.To is null ? "a plecat din departamentul " + move.From
            : $"s-a mutat din {move.From} în {move.To}";
        var department = move.From.Length > 0 ? move.From : null;
        var parts = new List<string>();
        if (move.Waiting > 0)
            parts.Add((move.Waiting == 1 ? "Un task deschis al său așteaptă" : $"{move.Waiting} task-uri deschise ale sale așteaptă")
                      + " să fie dat altcuiva; până atunci nu le mai lucrează nimeni.");
        if (move.Created > 0)
            parts.Add((move.Created == 1 ? "Un task creat de el și lucrat de altcineva are" : $"{move.Created} task-uri create de el și lucrate de alții au")
                      + " nevoie de un nou creator, care să primească răspunsul.");
        var manages = Manages(recipient, move.From);
        var what = string.Join(" ", parts) + $" Le găsești în {(manages ? "Echipă" : "Administrare")} → De realocat.";
        var url = publicUrl?.Trim().TrimEnd('/');
        var link = string.IsNullOrEmpty(url) ? null : manages ? $"{url}/?view=reassign" : $"{url}/admin.html#realocat";

        var text = new StringBuilder();
        text.Append("Bună, ").Append(recipient.DisplayName ?? recipient.Email).Append(",\n\n");
        text.Append(name).Append(' ').Append(where).Append(".\n").Append(what).Append('\n');
        if (department is not null) text.Append("\nCe a rezolvat în ").Append(department).Append(" rămâne în arhiva departamentului.\n");
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\nPrimești acest email pentru că ai un cont în Taskel. Poți opri notificările din Taskel, la Integrări → Notificări pe email.\n");

        static string E(string s) => SoftMail.E(s);
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html><body style=\"margin:0;padding:32px 14px;background:").Append(SoftMail.Cream).Append(';')
            .Append(SoftMail.Font).Append(";color:").Append(SoftMail.Ink).Append("\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\">")
            .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:520px;background:").Append(SoftMail.Cream)
            .Append(";border:1px solid ").Append(SoftMail.Edge).Append(";border-radius:28px;").Append(SoftMail.Raised).Append("\">")
            .Append("<tr><td style=\"padding:22px 26px 4px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>")
            .Append("<td style=\"font-size:15px;font-weight:700\">").Append(SoftMail.Logo())
            .Append("<span style=\"vertical-align:middle;margin-left:9px\">Taskel</span></td>")
            .Append("<td align=\"right\">").Append(SoftMail.Pill("De realocat", SoftMail.Tone.Accent)).Append("</td></tr></table></td></tr>")
            .Append("<tr><td style=\"padding:18px 26px 6px\">")
            .Append("<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:").Append(SoftMail.Muted).Append("\">Bună, ")
            .Append(E(recipient.DisplayName ?? recipient.Email)).Append(".</p>")
            .Append("<h1 style=\"margin:0 0 12px;font-size:22px;line-height:1.3;font-weight:700\">").Append(E(name)).Append(' ').Append(E(where)).Append("</h1>")
            .Append("<p style=\"margin:0 0 12px;font-size:14px;line-height:1.55\">").Append(E(what)).Append("</p>")
            .Append(department is null ? "" : $"<p style=\"margin:0 0 18px;font-size:13.5px;line-height:1.55;color:{SoftMail.Muted}\">Ce a rezolvat în {E(department)} rămâne în arhiva departamentului.</p>");
        if (link is not null)
        {
            html.Append("<p style=\"margin:0 0 24px\"><a href=\"").Append(E(link))
                .Append("\" style=\"display:inline-block;padding:12px 24px;border-radius:9999px;background:").Append(SoftMail.Coral)
                .Append(";color:").Append(SoftMail.Ink).Append(";font-weight:700;font-size:14.5px;text-decoration:none;").Append(SoftMail.RaisedSm)
                .Append("\">Realocă task-urile</a></p>");
        }
        html.Append("</td></tr><tr><td style=\"padding:14px 26px 22px;border-top:1px solid rgba(28,28,30,.08);color:").Append(SoftMail.Faint)
            .Append(";font-size:12px;line-height:1.55\">Primești acest email pentru că ai un cont în Taskel. Poți opri notificările din Taskel, la Integrări → Notificări pe email.</td></tr></table></td></tr></table></body></html>");

        return new EmailMessage(recipient.Email, $"De realocat: task-urile lui {name}", text.ToString(), html.ToString());
    }
}
