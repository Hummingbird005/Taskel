using System.Text;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Email;

/// <summary>
/// Tells people that one of their API tokens is about to expire: two weeks before, and again on the last day. Follows
/// the notification settings, as every email to people does.
/// </summary>
public class TokenNotifier(TaskelDbContext db, NotificationQueue queue, IntegrationSettings settings, ILogger<TokenNotifier> logger)
{
    /// <summary>How many days before it expires each email is; the interface warns from the first on.</summary>
    public const int FirstDays = 14;
    public const int LastDays = 1;

    /// <summary>
    /// Queues the warnings that are due, once each. Returns how many. Without a mail server nothing is marked as told,
    /// so they go when there is one.
    /// </summary>
    public async Task<int> WarnAsync(DateTime utcNow, CancellationToken ct = default)
    {
        if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured) return 0;
        var first = utcNow.AddDays(FirstDays);
        var last = utcNow.AddDays(LastDays);
        var due = await (from t in db.ApiTokens.AsNoTracking()
                         join u in db.Users.AsNoTracking() on t.UserId equals u.Id
                         where t.ExpiresAt > utcNow && t.ExpiresAt <= first
                               && (t.WarnedDays == null || (t.WarnedDays > LastDays && t.ExpiresAt <= last))
                               && u.LeftAt == null && u.EmailNotifications
                         orderby t.ExpiresAt
                         select new { Token = t, Owner = u }).ToListAsync(ct);
        var queued = 0;
        foreach (var (token, owner) in due.Select(d => (d.Token, d.Owner)))
        {
            var days = token.ExpiresAt <= last ? LastDays : FirstDays;
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                // Only if nothing changed since it was read: extended by its owner, or told by another server.
                var marked = await db.ApiTokens
                    .Where(t => t.Id == token.Id && t.ExpiresAt == token.ExpiresAt && t.WarnedDays == token.WarnedDays)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.WarnedDays, days), ct);
                if (marked == 0) continue;
                await queue.AddAsync(db, new Notice(owner.Id,
                    Compose(token, owner, days == LastDays, settings.Notifications.PublicUrl), TokenId: token.Id));
                await transaction.CommitAsync(ct);
                queued++;
                queue.Wake();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The warning about API token {TokenId} failed", token.Id);
            }
        }
        return queued;
    }

    /// <summary>Says the date, not "tomorrow": the email may leave, or be read, later than it was written.</summary>
    public static EmailMessage Compose(ApiToken token, User owner, bool last, string? publicUrl)
    {
        var expires = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(token.ExpiresAt!.Value, DateTimeKind.Utc), ProjectNotifier.Zone);
        var date = expires.ToString("d MMMM yyyy", ProjectNotifier.Romanian);
        var what = $"Token-ul API „{token.Name}” funcționează până pe {date}, ora {expires.ToString("HH:mm", ProjectNotifier.Romanian)}.";
        const string after = "După aceea, programul care îl folosește, de exemplu Outlook, nu mai poate trimite nimic în Taskel. "
                             + "Apasă Prelungește lângă el, la Integrări: token-ul rămâne același și nu ai nimic de schimbat în Outlook.";
        const string unused = "Dacă nu îl mai folosești, revocă-l sau lasă-l să expire.";
        var url = publicUrl?.Trim().TrimEnd('/');
        var link = string.IsNullOrEmpty(url) ? null : $"{url}/?view=integrations";
        var name = ProjectNotifier.NameOf(owner);

        var text = new StringBuilder();
        text.Append("Bună, ").Append(name).Append(",\n\n").Append(what).Append(' ').Append(after).Append("\n\n").Append(unused).Append('\n');
        if (link is not null) text.Append("\nDeschide în Taskel: ").Append(link).Append('\n');
        text.Append("\n--\n").Append(ProjectNotifier.Footer).Append('\n');

        var body = $"<p style=\"margin:0 0 6px;font-size:13.5px;line-height:1.5;color:{SoftMail.Muted}\">Bună, {SoftMail.E(name)}. {SoftMail.E(what)}</p>"
                   + ProjectNotifier.Title($"„{token.Name}” expiră pe {date}")
                   + ProjectNotifier.Paragraph(after) + ProjectNotifier.Paragraph(unused);
        var html = ProjectNotifier.Frame(last ? "Expiră în curând: ultima zi" : "Expiră în curând", body, link, "Deschide Integrări");
        return new EmailMessage(owner.Email, $"Token-ul Taskel „{token.Name}” expiră pe {date}", text.ToString(), html);
    }
}

/// <summary>Looks every hour for tokens about to expire, starting soon after the server does.</summary>
public sealed class TokenWarningScheduler(IServiceScopeFactory scopes, ILogger<TokenWarningScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var wait = FirstAfter; ; wait = Every)
        {
            await Task.Delay(wait, stoppingToken);
            try
            {
                using var scope = scopes.CreateScope();
                var queued = await scope.ServiceProvider.GetRequiredService<TokenNotifier>().WarnAsync(DateTime.UtcNow, stoppingToken);
                if (queued > 0) logger.LogInformation("Queued {Count} warnings about API tokens about to expire", queued);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The warnings about API tokens could not be prepared");
            }
        }
    }
}
