using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Auth;

/// <summary>How long an API token works before its owner has to extend it, and the deletion of those left expired.</summary>
public class TokenLifetime(TaskelDbContext db)
{
    public const string Setting = "tokens.validMonths";
    public const int DefaultMonths = 60;
    /// <summary>A hundred years.</summary>
    public const int MaxMonths = 1200;
    /// <summary>How long an expired token can still be extended, before it is deleted.</summary>
    public static readonly TimeSpan KeepExpired = TimeSpan.FromDays(30);
    private const string Never = "never";

    public static bool IsLongExpired(ApiToken token, DateTime now) => token.ExpiresAt < now - KeepExpired;

    /// <summary>For how many months a token works; null when tokens never expire.</summary>
    public async Task<int?> GetMonthsAsync(CancellationToken ct = default)
    {
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == Setting, ct);
        if (saved?.Value == Never) return null;
        // A value that cannot be read must not make tokens last forever.
        return int.TryParse(saved?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var months) && months is >= 1 and <= MaxMonths
            ? months
            : DefaultMonths;
    }

    /// <summary>When a token created or extended now expires.</summary>
    public async Task<DateTime?> NextExpiryAsync(CancellationToken ct = default) =>
        await GetMonthsAsync(ct) is { } months ? DateTime.UtcNow.AddMonths(months) : null;

    /// <summary>
    /// Changes the period. No token is left with more than the new one, counted from now; one that has less keeps it.
    /// </summary>
    /// <param name="months">Null: tokens never expire. Those that have a date keep it until they are extended.</param>
    public async Task SetMonthsAsync(int? months, CancellationToken ct = default)
    {
        var before = await GetMonthsAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == Setting, ct);
        if (saved is null) db.Settings.Add(new AppSetting { Key = Setting, Value = Text(months) });
        else saved.Value = Text(months);
        if (before != months)
        {
            var changes = new List<AuditChange> { new("validMonths", Text(before), Text(months)) };
            if (months is { } period)
            {
                var latest = DateTime.UtcNow.AddMonths(period);
                // In bulk, so not recorded token by token: the entry of the setting says how many.
                var shortened = await db.ApiTokens.Where(t => t.ExpiresAt == null || t.ExpiresAt > latest)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, latest), ct);
                if (shortened > 0) changes.Add(new AuditChange("tokensShortened", To: shortened.ToString(CultureInfo.InvariantCulture)));
            }
            db.Audit.Add(AuditActions.SettingsUpdated, targetType: AuditTargets.Settings, targetName: "tokens", changes: changes);
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>
    /// Deletes the tokens that expired more than <see cref="KeepExpired"/> ago, and returns how many. Also forgets the
    /// ended sessions whose cookies have expired.
    /// </summary>
    public async Task<int> CleanAsync(CancellationToken ct = default)
    {
        var before = DateTime.UtcNow - KeepExpired;
        // The tokens not in bulk: the audit log records each from the save.
        await db.EndedSessions.Where(s => s.ForgetAt < DateTime.UtcNow).ExecuteDeleteAsync(ct);
        var expired = await db.ApiTokens.Where(t => t.ExpiresAt < before).ToListAsync(ct);
        db.ApiTokens.RemoveRange(expired);
        await db.SaveChangesAsync(ct);
        return expired.Count;
    }

    private static string Text(int? months) => months?.ToString(CultureInfo.InvariantCulture) ?? Never;
}

/// <summary>Deletes long expired tokens soon after the server starts, then once a day.</summary>
public sealed class ExpiredTokenCleaner(IServiceScopeFactory scopes, ILogger<ExpiredTokenCleaner> logger) : BackgroundService
{
    private static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(12);
    private static readonly TimeSpan Every = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var wait = FirstAfter; ; wait = Every)
        {
            await Task.Delay(wait, stoppingToken);
            try
            {
                using var scope = scopes.CreateScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<TokenLifetime>().CleanAsync(stoppingToken);
                if (deleted > 0) logger.LogInformation("{Count} expired API tokens were deleted.", deleted);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Such as one revoked by its owner, or deleted by another server, meanwhile: the next run takes the rest.
                logger.LogWarning(ex, "Expired API tokens could not be deleted.");
            }
        }
    }
}
