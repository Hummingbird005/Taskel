using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Audit;

/// <summary>How long the audit log is kept, and the deletion of what is older.</summary>
public class AuditRetention(TaskelDbContext db)
{
    public const string Setting = "audit.keepMonths";
    public const int DefaultMonths = 12;
    /// <summary>A hundred years.</summary>
    public const int MaxMonths = 1200;
    private const string Never = "never";

    /// <summary>For how many months entries are kept; null when they are never deleted.</summary>
    public async Task<int?> GetMonthsAsync(CancellationToken ct = default)
    {
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == Setting, ct);
        if (saved is null) return DefaultMonths;
        // A value that cannot be read must not cost anyone their log.
        return int.TryParse(saved.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var months) && months is >= 1 and <= MaxMonths
            ? months
            : null;
    }

    /// <param name="months">Null: never delete.</param>
    public async Task SetMonthsAsync(int? months, CancellationToken ct = default)
    {
        var before = await GetMonthsAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == Setting, ct);
        if (saved is null) db.Settings.Add(new AppSetting { Key = Setting, Value = Text(months) });
        else saved.Value = Text(months);
        if (before != months)
        {
            db.Audit.Add(AuditActions.SettingsUpdated, targetType: AuditTargets.Settings, targetName: "audit",
                changes: [new AuditChange("keepMonths", Text(before), Text(months))]);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Deletes the entries older than the period, and records that it did, together. Returns how many.
    /// </summary>
    public async Task<int> CleanAsync(DateTime now, CancellationToken ct = default)
    {
        if (await GetMonthsAsync(ct) is not { } months) return 0;
        var before = now.AddMonths(-months);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var deleted = await db.AuditEntries.Where(e => e.At < before).ExecuteDeleteAsync(ct);
        if (deleted == 0) return 0;
        db.Audit.Add(AuditActions.LogCleaned, targetType: AuditTargets.Log, changes:
        [
            new AuditChange("rows", To: deleted.ToString(CultureInfo.InvariantCulture)),
            new AuditChange("olderThan", To: before.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))
        ]);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return deleted;
    }

    private static string Text(int? months) => months?.ToString(CultureInfo.InvariantCulture) ?? Never;
}

/// <summary>Cleans the audit log soon after the server starts, then once a day.</summary>
public sealed class AuditCleaner(IServiceScopeFactory scopes, ILogger<AuditCleaner> logger) : BackgroundService
{
    private static readonly TimeSpan FirstAfter = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Every = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var wait = FirstAfter; ; wait = Every)
        {
            await Task.Delay(wait, stoppingToken);
            try
            {
                using var scope = scopes.CreateScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<AuditRetention>().CleanAsync(DateTime.UtcNow, stoppingToken);
                if (deleted > 0) logger.LogInformation("{Count} old audit entries were deleted", deleted);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The old audit entries could not be deleted; it is tried again in a day");
            }
        }
    }
}
