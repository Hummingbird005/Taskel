using System.Globalization;
using System.Text.Json.Serialization;
using Taskel.Api.Email;

namespace Taskel.Api.Backups;

/// <summary>When copies are made and how many are kept. Days, weeks and hours are those of Romania.</summary>
/// <param name="Time">The local time of the daily copy, as <c>HH:mm</c>.</param>
/// <param name="KeepDaily">The last copy of each of so many days.</param>
/// <param name="KeepWeekly">Then the last copy of each of so many weeks.</param>
/// <param name="KeepMonthly">Then the last copy of each of so many months.</param>
public record BackupPlan(string Time, int KeepDaily, int KeepWeekly, int KeepMonthly)
{
    public const int MaxDaily = 90;
    public const int MaxWeekly = 104;
    public const int MaxMonthly = 120;

    public static readonly BackupPlan Default = new("02:00", 7, 4, 6);

    /// <summary>No copy is deleted sooner, so one made by hand before an update is not replaced by the next.</summary>
    public static readonly TimeSpan KeepAll = TimeSpan.FromDays(2);

    [JsonIgnore]
    public bool IsValid =>
        ParseTime(Time) is not null && KeepDaily is >= 1 and <= MaxDaily && KeepWeekly is >= 0 and <= MaxWeekly
        && KeepMonthly is >= 0 and <= MaxMonthly;

    public static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ProjectNotifier.Zone);

    /// <summary>The latest moment, in UTC, at which a copy was to be made.</summary>
    public DateTime PreviousRun(DateTime utcNow)
    {
        var today = DateOnly.FromDateTime(ToLocal(utcNow));
        var run = RunOn(today);
        return run <= utcNow ? run : RunOn(today.AddDays(-1));
    }

    public DateTime NextRun(DateTime utcNow)
    {
        var today = DateOnly.FromDateTime(ToLocal(utcNow));
        var run = RunOn(today);
        return run > utcNow ? run : RunOn(today.AddDays(1));
    }

    private DateTime RunOn(DateOnly day)
    {
        var local = day.ToDateTime(ParseTime(Time) ?? ParseTime(Default.Time)!.Value);
        // The hour skipped when summer time starts.
        if (ProjectNotifier.Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, ProjectNotifier.Zone);
    }

    /// <summary>
    /// Which of the copies are no longer needed. Days, weeks and months are counted among those that have a copy, so
    /// none is lost only because the server was off for a while.
    /// </summary>
    public IReadOnlyList<BackupCopy> Expired(IEnumerable<BackupCopy> copies, DateTime utcNow)
    {
        var newestFirst = copies.OrderByDescending(c => c.At).ToList();
        var kept = new HashSet<string>(newestFirst.Take(1).Concat(newestFirst.Where(c => c.At > utcNow - KeepAll)).Select(c => c.Name));
        Keep(KeepDaily, d => d.Date);
        Keep(KeepWeekly, d => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)));
        Keep(KeepMonthly, d => new DateTime(d.Year, d.Month, 1));
        return [.. newestFirst.Where(c => !kept.Contains(c.Name))];

        void Keep(int count, Func<DateTime, DateTime> period) =>
            kept.UnionWith(newestFirst.GroupBy(c => period(ToLocal(c.At))).Take(count).Select(g => g.First().Name));
    }
}
