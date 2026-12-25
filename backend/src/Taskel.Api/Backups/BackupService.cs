using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Taskel.Api.Attachments;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Backups;

/// <summary>The last copy that failed.</summary>
/// <param name="Problem">One of <see cref="BackupProblems"/>.</param>
/// <param name="Detail">In the words of PostgreSQL or of the system.</param>
public record BackupFailure(DateTime At, string Problem, string Detail);

/// <summary>Makes a copy of the database and of the uploaded files, checks it, and deletes those no longer needed.</summary>
public class BackupService(
    TaskelDbContext db, AttachmentStore store, BackupNotifier notifier, DiskReader disks, IOptions<BackupOptions> options,
    IConfiguration configuration, ILogger<BackupService> logger)
{
    public const string PlanSetting = "backup.plan";
    public const string FailureSetting = "backup.lastFailure";
    /// <summary>When the data of the last good copy was read.</summary>
    public const string LastGoodSetting = "backup.lastGood";
    public const string DisksSetting = "backup.disks";
    /// <summary>After this long without a good copy, administrators see a warning on every page.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(2);
    /// <summary>How long what was found out about the disks is believed.</summary>
    private static readonly TimeSpan DisksValid = TimeSpan.FromHours(6);
    private const int MaxDetail = 400;
    /// <summary>Held while a copy is made, so two servers do not make one at once.</summary>
    public const long Lock = 0x7461736B_62616B31;
    /// <summary>A folder on the network that does not answer must not hold up the page.</summary>
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);

    private readonly string _connectionString = configuration.GetConnectionString("Taskel")!;

    /// <summary>Null when no copies are made.</summary>
    public string? Folder => string.IsNullOrWhiteSpace(options.Value.Path) ? null : options.Value.Path.Trim();

    private PostgresTools Tools => new(options.Value.PostgresBin, _connectionString);

    /// <summary>What keeps copies from being made, seen from the configuration alone; null when nothing.</summary>
    public string? ConfigurationProblem() =>
        Folder is null ? null
        : !Path.IsPathFullyQualified(Folder) ? BackupProblems.RelativeFolder
        : !Tools.AreFound() ? BackupProblems.Tools
        : null;

    public async Task<BackupPlan> GetPlanAsync(CancellationToken ct = default) =>
        await db.ReadSettingAsync<BackupPlan>(PlanSetting, ct) is { IsValid: true } plan ? plan : BackupPlan.Default;

    public async Task SetPlanAsync(BackupPlan plan, CancellationToken ct = default)
    {
        var before = await GetPlanAsync(ct);
        await db.WriteSettingAsync(PlanSetting, plan, ct);
        if (before != plan)
        {
            static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);
            var changes = new List<AuditChange>();
            if (before.Time != plan.Time) changes.Add(new("backupTime", before.Time, plan.Time));
            if (before.KeepDaily != plan.KeepDaily) changes.Add(new("keepDaily", Text(before.KeepDaily), Text(plan.KeepDaily)));
            if (before.KeepWeekly != plan.KeepWeekly) changes.Add(new("keepWeekly", Text(before.KeepWeekly), Text(plan.KeepWeekly)));
            if (before.KeepMonthly != plan.KeepMonthly) changes.Add(new("keepMonthly", Text(before.KeepMonthly), Text(plan.KeepMonthly)));
            db.Audit.Add(AuditActions.SettingsUpdated, targetType: AuditTargets.Settings, targetName: "backups", changes: changes);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The last failure, if no copy was made since. A restored database may bring back one from before: it was read
    /// while the copy that ended that failure was being made.
    /// </summary>
    public async Task<BackupFailure?> LastFailureAsync(CancellationToken ct = default)
    {
        var failure = await db.ReadSettingAsync<BackupFailure>(FailureSetting, ct);
        return failure is not null && await LastGoodAsync(ct) is { } good && good >= failure.At ? null : failure;
    }

    /// <summary>When the last good copy was made, without asking the folder, which may not answer; null when not known.</summary>
    public async Task<DateTime?> LastGoodAsync(CancellationToken ct = default) =>
        (await db.ReadSettingAsync<LastGood>(LastGoodSetting, ct))?.At;

    /// <summary>
    /// Remembers the newest copy in the folder, if that is news: after a restore the database knows only of older ones.
    /// </summary>
    public async Task RememberGoodAsync(DateTime at, CancellationToken ct = default)
    {
        if (await LastGoodAsync(ct) >= at) return;
        await db.WriteSettingAsync(LastGoodSetting, new LastGood(at), ct);
        await db.SaveChangesAsync(ct);
    }

    private sealed record LastGood(DateTime At);

    /// <summary>What administrators are warned of on every page.</summary>
    public async Task<BackupWarnings> WarningsAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var good = await LastGoodAsync(ct);
        var stale = Folder is not null && (good is null ? await LastFailureAsync(ct) is not null : good < utcNow - StaleAfter);
        return new BackupWarnings(stale, good, [.. (await DisksAsync(utcNow, ct)).Where(d => d.IsLow)]);
    }

    /// <summary>The disks with Taskel's files and copies, as last looked at.</summary>
    public async Task<List<DiskState>> DisksAsync(DateTime utcNow, CancellationToken ct = default) =>
        [.. (await db.ReadSettingAsync<List<DiskState>>(DisksSetting, ct) ?? []).Where(d => d.At > utcNow - DisksValid)];

    /// <summary>Looks how much space is left, and tells the administrators by email when it is little.</summary>
    public async Task CheckDisksAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var before = await db.ReadSettingAsync<List<DiskState>>(DisksSetting, ct) ?? [];
        var data = await FreeAsync(store.Root, ct);
        var copies = Folder is { } folder && Path.IsPathFullyQualified(folder) ? await FreeAsync(folder, ct) : null;
        var found = new List<DiskState>();
        void Add(string kind, DiskSpace space) =>
            found.Add(new DiskState(kind, space.FreeBytes, space.TotalBytes, utcNow, before.FirstOrDefault(d => d.Kind == kind)?.MailedAt));
        // The same disk, asked twice within a moment, has the same size and almost the same space left.
        if (data is not null && copies is not null && data.TotalBytes == copies.TotalBytes && Math.Abs(data.FreeBytes - copies.FreeBytes) < 64 << 20)
        {
            Add(DiskState.Both, copies);
        }
        else
        {
            if (data is not null) Add(DiskState.Files, data);
            if (copies is not null) Add(DiskState.Backups, copies);
        }
        // One that did not answer now is kept as it was, until it is too old: also when it was last told about.
        found.AddRange(before.Where(d => (data is null && d.Kind == DiskState.Files) || (copies is null && Folder is not null && d.Kind == DiskState.Backups)));
        await db.WriteSettingAsync(DisksSetting, found, ct);
        await db.SaveChangesAsync(ct);
        await notifier.DisksAsync(found, utcNow, ct);
    }

    private async Task<DiskSpace?> FreeAsync(string path, CancellationToken ct)
    {
        try
        {
            return await Task.Run(() => disks.Read(path), ct).WaitAsync(ListTimeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The free space of a disk could not be read");
            return null;
        }
    }

    /// <summary>The copies in the folder, newest first; null when it does not answer or cannot be read.</summary>
    public async Task<List<BackupCopy>?> ListAsync(CancellationToken ct = default)
    {
        if (Folder is not { } folder || !Path.IsPathFullyQualified(folder)) return [];
        try
        {
            return await Task.Run(new BackupFolder(folder).List, ct).WaitAsync(ListTimeout, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            logger.LogWarning(ex, "The backup folder could not be read");
            return null;
        }
    }

    /// <summary>
    /// Makes a copy. Null when another server is making one. A failure is remembered, for the settings page, and
    /// thrown as <see cref="BackupException"/>; the copies there are stay as they were.
    /// </summary>
    public async Task<BackupCopy?> RunAsync(bool manual, CancellationToken ct = default)
    {
        try
        {
            var copy = await CopyAsync(manual, ct);
            if (copy is not null)
            {
                await RememberGoodAsync(copy.At, CancellationToken.None);
                await db.Settings.Where(s => s.Key == FailureSetting || s.Key == BackupNotifier.FailureMailedSetting)
                    .ExecuteDeleteAsync(CancellationToken.None);
            }
            return copy;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            var failure = ex as BackupException ?? new BackupException(
                ex is IOException or UnauthorizedAccessException ? BackupProblems.Folder : BackupProblems.Other, ex.GetBaseException().Message, ex);
            var detail = failure.Message.ReplaceLineEndings(" ").Replace("\0", "");
            if (detail.Length > MaxDetail) detail = detail[..MaxDetail];
            await RememberAsync(new BackupFailure(DateTime.UtcNow, failure.Problem, detail));
            throw failure;
        }
    }

    private async Task<BackupCopy?> CopyAsync(bool manual, CancellationToken ct)
    {
        if (Folder is not { } path) throw new InvalidOperationException("No backup folder is configured.");
        if (ConfigurationProblem() is { } problem) throw new BackupException(problem, $"The backup configuration cannot be used ({problem}).");
        var folder = new BackupFolder(path);

        // Its own connection, not one of the pool: closing it lets go of the lock whatever happens.
        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(_connectionString) { Pooling = false, CommandTimeout = 0 }.ConnectionString);
        await connection.OpenAsync(ct);
        if (await ScalarAsync(connection, $"SELECT pg_try_advisory_lock({Lock})", ct) is not true) return null;

        var at = DateTime.UtcNow;
        var name = folder.NewName(at);
        var work = folder.Begin(name);

        // Most of the files first, before the snapshot: the first time there may be many, and a transaction left open
        // for long holds up the database's own cleaning.
        await CopyFilesAsync(folder, await StoredFilesAsync(connection, ct), ct);

        // The list of files and the dump are read as of the same moment.
        await ExecuteAsync(connection, "SET idle_in_transaction_session_timeout = 0", ct);
        List<StoredFile> files;
        var dump = Path.Combine(work, BackupFolder.DumpFile);
        string? migration;
        await using (var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct))
        {
            var snapshot = (string)(await ScalarAsync(connection, "SELECT pg_export_snapshot()", ct))!;
            at = DateTime.UtcNow;
            files = await StoredFilesAsync(connection, ct);
            migration = await ScalarAsync(connection, """SELECT max("MigrationId") FROM "__EFMigrationsHistory" """, ct) as string;
            await Tools.DumpAsync(dump, snapshot, ct);
        }
        var missing = await CopyFilesAsync(folder, files, ct);
        await Tools.VerifyAsync(dump, ct);
        var present = files.Where(f => !missing.Contains(f.Name)).ToList();
        if (present.FirstOrDefault(f => !folder.HasFile(f.Name, f.Size)) is { } damaged)
            throw new BackupException(BackupProblems.Verify, $"The file {damaged.Name} was not copied whole.");

        var copy = new BackupCopy(name, at, manual, migration, new FileInfo(dump).Length, present.Count, present.Sum(f => f.Size), missing.Count);
        folder.Finish(copy, present.Select(f => f.Name));
        if (missing.Count > 0) logger.LogWarning("{Count} files named in the database are not on the server, so not in the backup", missing.Count);

        // The copy is good, whatever happens to the old ones.
        try
        {
            folder.Delete((await GetPlanAsync(ct)).Expired(folder.List(), DateTime.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The old backups could not be deleted; it is tried again after the next one");
        }
        return copy;
    }

    private sealed record StoredFile(string Name, long Size);

    /// <summary>Adds the files that are not in the folder yet. Returns those that are not on the server.</summary>
    private async Task<HashSet<string>> CopyFilesAsync(BackupFolder folder, List<StoredFile> files, CancellationToken ct)
    {
        var missing = new HashSet<string>();
        foreach (var file in files.Where(f => !folder.HasFile(f.Name, f.Size)))
        {
            await using var content = store.Open(file.Name);
            if (content is null) missing.Add(file.Name);
            else await folder.AddFileAsync(file.Name, content, ct);
        }
        return missing;
    }

    private static async Task<List<StoredFile>> StoredFilesAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(
            """SELECT "StoredName", "Size" FROM task_attachments UNION SELECT "StoredName", "Size" FROM project_files ORDER BY 1""", connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var files = new List<StoredFile>();
        while (await reader.ReadAsync(ct)) files.Add(new StoredFile(reader.GetString(0), reader.GetInt64(1)));
        return files;
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(ct);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task RememberAsync(BackupFailure failure)
    {
        try
        {
            await db.WriteSettingAsync(FailureSetting, failure, CancellationToken.None);
            await db.SaveChangesAsync(CancellationToken.None);
            await notifier.FailedAsync(failure.Problem, await LastGoodAsync(CancellationToken.None));
        }
        catch (Exception ex)
        {
            // Such as the database being down, which is why the copy failed too.
            logger.LogError(ex, "The failure of the backup could not be saved, or told to the administrators");
        }
    }
}
