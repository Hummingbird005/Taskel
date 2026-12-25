using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Email;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Backups;

/// <summary>
/// Tells the administrators by email that a copy failed or that a disk is almost full. Follows the notification
/// settings, as every email to people does; without a mail server nothing is marked as told.
/// </summary>
public class BackupNotifier(TaskelDbContext db, NotificationQueue queue, IntegrationSettings settings, IOptions<AuthOptions> authOptions)
{
    /// <summary>There since the first email about copies that fail, until one succeeds.</summary>
    public const string FailureMailedSetting = "backup.failureMailed";
    /// <summary>While copies keep failing, tried every hour, one email a day.</summary>
    public static readonly TimeSpan FailureAgainAfter = TimeSpan.FromDays(1);
    public static readonly TimeSpan DiskAgainAfter = TimeSpan.FromDays(7);

    private sealed record Mailed(DateTime At);

    private bool CanMail => settings.Notifications.Enabled && settings.Smtp.IsConfigured;

    /// <param name="problem">One of <see cref="BackupProblems"/>.</param>
    /// <param name="lastGood">When the last good copy was made; null when there is none.</param>
    public async Task FailedAsync(string problem, DateTime? lastGood)
    {
        var now = DateTime.UtcNow;
        if (!CanMail || (await db.ReadSettingAsync<Mailed>(FailureMailedSetting, default))?.At > now - FailureAgainAfter) return;
        await db.WriteSettingAsync(FailureMailedSetting, new Mailed(now), default);
        var last = lastGood is { } at ? $"Ultima copie bună este din {Date(at)}." : "Încă nu există nicio copie bună.";
        await SendAsync("Copii de siguranță", "Copia de siguranță Taskel nu a reușit",
        [
            ProblemText(problem), last,
            "Copia zilnică este încercată din nou la fiecare oră, până reușește. Dacă nu reușește nici mâine, primești alt email."
        ], default);
    }

    public async Task DisksAsync(List<DiskState> disks, DateTime utcNow, CancellationToken ct)
    {
        var due = disks.Where(d => d.IsLow && !(d.MailedAt > utcNow - DiskAgainAfter)).ToList();
        if (due.Count == 0 || !CanMail) return;
        await db.WriteSettingAsync(BackupService.DisksSetting, disks.Select(d => due.Contains(d) ? d with { MailedAt = utcNow } : d).ToList(), ct);
        await SendAsync("Spațiu pe disc", "Se termină spațiul pe serverul Taskel",
        [
            .. due.Select(d => $"Pe {DiskName(d.Kind)} mai sunt liberi {Size(d.FreeBytes)} din {Size(d.TotalBytes)}."),
            "Când discul se umple, nu se mai pot atașa fișiere sau nu se mai pot face copii de siguranță. "
            + "Eliberează spațiu, mărește discul sau păstrează mai puține copii."
        ], ct);
    }

    /// <summary>Queues the email together with what the caller marked, so both are kept or neither.</summary>
    private async Task SendAsync(string label, string title, IReadOnlyList<string> paragraphs, CancellationToken ct)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await db.SaveChangesAsync(ct);
            var notices = (await AdministratorsAsync(ct))
                .Select(a => new Notice(a.Id, Compose(a, label, title, paragraphs, settings.Notifications.PublicUrl))).ToList();
            await queue.AddAsync(db, notices);
            await transaction.CommitAsync(ct);
        }
        queue.Wake();
    }

    private async Task<List<User>> AdministratorsAsync(CancellationToken ct)
    {
        var auth = authOptions.Value;
        var emails = auth.AdminEmails.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim().ToLowerInvariant()).ToList();
        var people = await db.Users.AsNoTracking()
            .Where(u => u.LeftAt == null && u.EmailNotifications && (u.Role == UserRole.Admin || emails.Contains(u.Email.ToLower())))
            .ToListAsync(ct);
        return [.. people.Where(u => auth.EffectiveRole(u) == UserRole.Admin)];
    }

    public static EmailMessage Compose(User recipient, string label, string title, IReadOnlyList<string> paragraphs, string? publicUrl)
    {
        var url = publicUrl?.Trim().TrimEnd('/');
        var link = string.IsNullOrEmpty(url) ? null : $"{url}/admin.html#setari";
        var name = ProjectNotifier.NameOf(recipient);

        var text = new StringBuilder();
        text.Append("Bună, ").Append(name).Append(",\n\n").Append(title).Append(".\n\n").AppendJoin("\n\n", paragraphs).Append('\n');
        text.Append("\nDetaliile sunt în Administrare → Setări sistem → Copii de siguranță.\n");
        if (link is not null) text.Append("Deschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(ProjectNotifier.Footer).Append('\n');

        var body = $"<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:{SoftMail.Muted}\">Bună, {SoftMail.E(name)}.</p>"
                   + ProjectNotifier.Title(title) + string.Concat(paragraphs.Select(ProjectNotifier.Paragraph))
                   + ProjectNotifier.Paragraph("Detaliile sunt în Administrare → Setări sistem → Copii de siguranță.");
        return new EmailMessage(recipient.Email, title, text.ToString(), ProjectNotifier.Frame(label, body, link, "Deschide Setări sistem"));
    }

    // The server's own words stay in the interface: they may name accounts and folders.
    private static string ProblemText(string problem) => problem switch
    {
        BackupProblems.RelativeFolder => "Folderul din configurația serverului nu este o cale completă.",
        BackupProblems.Folder => "Folderul pentru copii nu poate fi folosit: lipsește, este plin sau Taskel nu are voie să scrie în el.",
        BackupProblems.Tools => "Pe server lipsesc programele PostgreSQL (pg_dump și pg_restore).",
        BackupProblems.Dump => "Baza de date nu a putut fi copiată.",
        BackupProblems.Verify => "Copia făcută nu a putut fi citită înapoi, deci nu a fost păstrată.",
        _ => "A apărut o eroare neașteptată."
    };

    private static string DiskName(string kind) => kind switch
    {
        DiskState.Files => "discul cu fișierele atașate",
        DiskState.Backups => "discul cu copiile de siguranță",
        _ => "discul cu fișierele atașate și copiile de siguranță"
    };

    private static string Date(DateTime utc) => BackupPlan.ToLocal(utc).ToString("d MMMM yyyy, HH:mm", ProjectNotifier.Romanian);

    private static string Size(long bytes) => bytes < 1L << 30
        ? (bytes / (double)(1 << 20)).ToString("0", CultureInfo.InvariantCulture) + " MB"
        : (bytes / (double)(1L << 30)).ToString("0.#", ProjectNotifier.Romanian) + " GB";
}
