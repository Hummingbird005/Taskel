using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Taskel.Api.Auth;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Directory;

/// <summary>
/// Compares Taskel's directory accounts with Active Directory and brings them in step, as a sign-in would, without
/// waiting for the person to sign in: name, email, role, groups, and the department (a change is a move, see
/// <see cref="DepartmentMoves"/>). An account removed or disabled in the directory, or out of the required group,
/// leaves the organization (<see cref="AccountLifecycle"/>); one the sync deactivated comes back when the directory
/// lets it in again. Only accounts Taskel already has are looked at: new ones are still created at their first sign-in.
/// <para>
/// Everything is read first. When more people would move or leave than the safety limit allows, nothing is applied and
/// the run waits for an administrator, who can apply it anyway. One run at a time, across servers.
/// </para>
/// </summary>
public class DirectorySync(
    TaskelDbContext db,
    IntegrationSettings settings,
    IDirectorySource directory,
    AccountLifecycle lifecycle,
    IOptions<AuthOptions> authOptions,
    ILogger<DirectorySync> logger)
{
    /// <summary>The PostgreSQL advisory lock that keeps runs from overlapping, on one server or several.</summary>
    private const long LockKey = 0x7A5C_0001;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Runs a sync now. Returns null when another run is in progress.</summary>
    /// <param name="force">Applies the changes even above the safety limit (after a blocked run).</param>
    public async Task<DirectorySyncRun?> RunAsync(DirectorySyncTrigger trigger, Guid? startedBy, bool force, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            if (!await TryLockAsync(ct)) return null;
            try
            {
                return await RunLockedAsync(trigger, startedBy, force, ct);
            }
            finally
            {
                await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_unlock({LockKey})", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<bool> TryLockAsync(CancellationToken ct) =>
        await db.Database.SqlQueryRaw<bool>($"SELECT pg_try_advisory_lock({LockKey}) AS \"Value\"").SingleAsync(ct);

    private async Task<DirectorySyncRun> RunLockedAsync(DirectorySyncTrigger trigger, Guid? startedBy, bool force, CancellationToken ct)
    {
        db.Audit.Following = AuditVia.Directory;
        // A run still marked as running was cut short: no run can be in progress while this one holds the lock.
        await db.DirectorySyncRuns.Where(r => r.Outcome == DirectorySyncOutcome.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Outcome, DirectorySyncOutcome.Failed)
                .SetProperty(r => r.Message, "Interrupted: the server stopped during the run."), ct);

        var run = new DirectorySyncRun { Trigger = trigger, StartedById = startedBy };
        db.DirectorySyncRuns.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            await CompareAndApplyAsync(run, settings.DirectoryCopy(), force, ct);
        }
        catch (DirectoryUnavailableException ex)
        {
            Fail(run, ex.Message + (ex.InnerException is { } inner ? " " + Innermost(inner) : ""));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "The directory sync failed");
            db.ChangeTracker.Clear();
            db.Attach(run);
            Fail(run, "The sync stopped with an error; what was applied before it stays. " + Innermost(ex));
        }

        run.FinishedAt = DateTime.UtcNow;
        await RecordAsync(run);
        await db.SaveChangesAsync(CancellationToken.None);
        await ForgetOldRunsAsync();
        logger.LogInformation(
            "Directory sync {Outcome}: {Checked} checked, {Updated} updated, {Moved} moved, {Left} left, {Reactivated} back",
            run.Outcome, run.Checked, run.Updated, run.Moved, run.Left, run.Reactivated);
        return run;
    }

    /// <summary>The run itself, in the audit log: started by an administrator, or by the schedule.</summary>
    private async Task RecordAsync(DirectorySyncRun run)
    {
        var startedBy = run.StartedById is { } id ? await db.Users.FirstOrDefaultAsync(u => u.Id == id, CancellationToken.None) : null;
        // The counts of what was applied; a blocked run applied nothing.
        var changes = run.Outcome == DirectorySyncOutcome.Blocked ? [] : new[]
        {
            ("checked", run.Checked), ("updated", run.Updated), ("moved", run.Moved), ("left", run.Left), ("reactivated", run.Reactivated)
        }.Where(c => c.Item2 > 0).Select(c => new AuditChange(c.Item1, To: c.Item2.ToString(CultureInfo.InvariantCulture))).ToList();
        var (result, reason) = run.Outcome switch
        {
            DirectorySyncOutcome.Succeeded => (AuditResult.Succeeded, (string?)null),
            DirectorySyncOutcome.Blocked => (AuditResult.Refused, "above-safety-limit"),
            _ => (AuditResult.Failed, "sync-failed")
        };
        db.Audit.Add(AuditActions.DirectorySynced, result, reason, AuditVia.Directory, AuditTargets.Settings,
            targetName: IntegrationKinds.Directory, changes: changes, by: startedBy);
    }

    private async Task CompareAndApplyAsync(DirectorySyncRun run, DirectoryOptions options, bool force, CancellationToken ct)
    {
        if (!options.CanSync)
        {
            Fail(run, "Set up Active Directory sign-in and the sync's service account first.");
            return;
        }

        var found = (await directory.ReadAccountsAsync(options, ct))
            .GroupBy(a => a.DirectoryId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        if (found.Count == 0)
        {
            Fail(run, "The directory returned no accounts: check where to look for users and that the service account may read them.");
            return;
        }

        var users = await db.Users.Where(u => u.DirectoryId != null).ToListAsync(ct);
        run.Checked = users.Count;
        var auth = authOptions.Value;

        // What would change, before anything is applied.
        var leaving = new List<(User User, string Reason)>();
        var back = new List<(User User, DirectoryUser From)>();
        var staying = new List<(User User, DirectoryUser From)>();
        foreach (var user in users)
        {
            found.TryGetValue(user.DirectoryId!, out var account);
            var reason = account?.State switch
            {
                null => "missing",
                DirectoryAccountState.Disabled => "disabled",
                DirectoryAccountState.NotInRequiredGroup => "not-in-group",
                _ => null
            };
            if (account is { State: DirectoryAccountState.Unusable }) continue;
            if (reason is not null)
            {
                // A configured administrator is never shut out by the sync, like by hand.
                if (user.LeftAt is null && !auth.IsConfiguredAdmin(user)) leaving.Add((user, reason));
                continue;
            }
            if (user.LeftAt is not null)
            {
                // Only those the sync deactivated come back by themselves; an administrator's decision stands.
                if (user.LeftByDirectory) back.Add((user, account!.User!));
                continue;
            }
            staying.Add((user, account!.User!));
        }

        var moving = staying
            .Where(s => s.From.Department is { } to && !string.IsNullOrWhiteSpace(s.User.Department)
                        && !string.Equals(s.User.Department.Trim(), to.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        var changes = leaving.Select(l => new DirectorySyncChange(l.User.Id, NameOf(l.User), l.User.Department, null, l.Reason))
            .Concat(moving.Select(m => new DirectorySyncChange(m.User.Id, NameOf(m.User), m.User.Department, m.From.Department, null)))
            .ToList();
        run.Changes = changes.Count == 0 ? null : JsonSerializer.Serialize(changes.Take(DirectorySyncRun.MaxListedChanges), Json);

        var active = users.Count(u => u.LeftAt is null);
        var limit = Limit(active, options.SyncMaxChangesPercent);
        if (changes.Count > limit && !force)
        {
            run.Outcome = DirectorySyncOutcome.Blocked;
            run.Moved = moving.Count;
            run.Left = leaving.Count;
            run.Message = $"{changes.Count} people would move or leave, more than the safety limit of {limit}. Nothing was changed.";
            return;
        }

        // Those coming back first, so they are updated with the others.
        foreach (var (user, from) in back)
        {
            await lifecycle.ReactivateAsync(user, save: false, ct);
            staying.Add((user, from));
            run.Reactivated++;
        }

        // Names, emails, roles and departments, saved together: the moves among them run as one.
        var emails = users.Select(u => u.Email).ToHashSet(StringComparer.Ordinal);
        foreach (var other in await db.Users.Where(u => u.DirectoryId == null).Select(u => u.Email).ToListAsync(ct)) emails.Add(other);
        var moved = moving.Select(m => m.User.Id).ToHashSet();
        foreach (var (user, from) in staying)
        {
            var before = (user.DisplayName, user.Email, user.Role, user.IsAdmin, user.Department);
            DirectoryAccounts.Apply(user, from);
            // The address changed in the directory and is free here: follow it.
            if (from.Email != user.Email && emails.Add(from.Email))
            {
                emails.Remove(user.Email);
                user.Email = from.Email;
            }
            if (moved.Contains(user.Id)) run.Moved++;
            else if (before != (user.DisplayName, user.Email, user.Role, user.IsAdmin, user.Department)) run.Updated++;
        }
        await db.SaveChangesAsync(ct);

        if (options.SyncGroups) run.Updated += await SyncGroupsAsync(staying, ct);

        var departures = new List<DepartmentMove>();
        foreach (var (user, _) in leaving)
        {
            if (await lifecycle.LeaveAsync(user, byDirectory: true, notify: false, ct) is { } move) departures.Add(move);
            run.Left++;
        }
        if (departures.Count > 0) await lifecycle.NotifyAsync(departures, ct);
        run.Outcome = DirectorySyncOutcome.Succeeded;
    }

    /// <summary>
    /// Makes everyone's directory group memberships match the directory, with one read of the groups and one save,
    /// as <see cref="ExternalAccounts.SyncGroupsAsync"/> does for one person at sign-in. Returns how many people's
    /// groups changed whose other details did not.
    /// </summary>
    private async Task<int> SyncGroupsAsync(IReadOnlyList<(User User, DirectoryUser From)> people, CancellationToken ct)
    {
        var groups = await db.Groups.Where(g => g.Kind == GroupKind.Directory && g.DirectoryDn != null)
            .ToDictionaryAsync(g => g.DirectoryDn!, ct);
        var memberships = (await db.GroupMembers
                .Where(m => db.Groups.Any(g => g.Id == m.GroupId && g.Kind == GroupKind.Directory))
                .Select(m => new { m.GroupId, m.UserId })
                .ToListAsync(ct))
            .ToLookup(m => m.UserId, m => m.GroupId);

        var changed = 0;
        foreach (var (user, from) in people)
        {
            if (from.Groups is null) continue;
            var wanted = new HashSet<Guid>();
            foreach (var external in from.Groups.DistinctBy(g => g.Dn.ToLowerInvariant()))
            {
                var key = external.Dn.ToLowerInvariant();
                if (!groups.TryGetValue(key, out var group))
                {
                    group = new Group { Kind = GroupKind.Directory, DirectoryDn = key, Name = external.Name };
                    db.Groups.Add(group);
                    groups[key] = group;
                }
                else if (group.Name != external.Name)
                {
                    group.Name = external.Name;
                }
                wanted.Add(group.Id);
            }

            var current = memberships[user.Id].ToHashSet();
            if (current.SetEquals(wanted)) continue;
            foreach (var id in current.Except(wanted)) db.GroupMembers.Remove(new GroupMember { GroupId = id, UserId = user.Id });
            foreach (var id in wanted.Except(current)) db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = user.Id });
            changed++;
        }
        await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>How many moves and departures a run may apply on its own.</summary>
    public static int Limit(int activeAccounts, int percent) =>
        Math.Max(DirectoryOptions.SyncMinimumLimit, (int)Math.Ceiling(activeAccounts * Math.Clamp(percent, 1, 100) / 100.0));

    private async Task ForgetOldRunsAsync()
    {
        var keepFrom = await db.DirectorySyncRuns.OrderByDescending(r => r.StartedAt).Skip(DirectorySyncRun.Kept - 1)
            .Select(r => (DateTime?)r.StartedAt).FirstOrDefaultAsync();
        if (keepFrom is { } from)
            await db.DirectorySyncRuns.Where(r => r.StartedAt < from).ExecuteDeleteAsync();
    }

    private static void Fail(DirectorySyncRun run, string message)
    {
        run.Outcome = DirectorySyncOutcome.Failed;
        run.Message = message.Length > 1000 ? message[..1000] : message;
    }

    private static string NameOf(User user) => user.DisplayName ?? user.Email;

    private static string Innermost(Exception ex)
    {
        while (ex.InnerException is not null) ex = ex.InnerException;
        return ex.Message;
    }
}

/// <summary>Starts a directory sync when one is due: every <see cref="DirectoryOptions.SyncIntervalHours"/>, when switched on.</summary>
public sealed class DirectorySyncScheduler(IServiceScopeFactory scopes, IntegrationSettings settings, ILogger<DirectorySyncScheduler> logger)
    : BackgroundService
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckEvery);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var options = settings.Directory;
                if (!options.SyncEnabled || !options.CanSync) continue;
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TaskelDbContext>();
                var last = await db.DirectorySyncRuns.MaxAsync(r => (DateTime?)r.StartedAt, stoppingToken);
                if (NextRun(last, options, DateTime.UtcNow) > DateTime.UtcNow) continue;
                await scope.ServiceProvider.GetRequiredService<DirectorySync>()
                    .RunAsync(DirectorySyncTrigger.Scheduled, null, force: false, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The scheduled directory sync could not start");
            }
        }
    }

    /// <summary>When the next scheduled run is due: an interval after the last run, or now when there was none.</summary>
    public static DateTime NextRun(DateTime? lastStarted, DirectoryOptions options, DateTime now) =>
        lastStarted is { } last ? last.AddHours(Math.Clamp(options.SyncIntervalHours, 1, 168)) : now;
}
