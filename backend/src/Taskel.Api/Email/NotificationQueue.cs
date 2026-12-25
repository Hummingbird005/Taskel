using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Integrations;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Email;

/// <summary>
/// A notification waiting to be sent, or one that could not be. The row is deleted as soon as the mail server takes
/// the message: its text is the text of a task, and is not kept longer than needed.
/// </summary>
public class OutgoingEmail
{
    public const int MaxErrorLength = 500;

    /// <summary>Given by the database, in order.</summary>
    public long Id { get; init; }
    public DateTime CreatedAt { get; init; }
    /// <summary>Who it is for; it goes to the address they have when it is sent.</summary>
    public Guid RecipientId { get; init; }
    /// <summary>The task it tells about: not sent to someone who can no longer open it.</summary>
    public Guid? TaskId { get; init; }
    /// <summary>The project it tells about: not sent to someone who is no longer in it.</summary>
    public Guid? ProjectId { get; init; }
    /// <summary>The API token about to expire that it tells about: not sent once the token is extended or revoked.</summary>
    public Guid? TokenId { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
    public string? HtmlBody { get; init; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; }
    /// <summary>After this it is not sent any more: old news misleads.</summary>
    public DateTime GiveUpAt { get; set; }
    /// <summary>Set while a server is sending it, so another one does not; past, that server stopped halfway.</summary>
    public DateTime? LeasedUntil { get; set; }
    /// <summary>When it was given up; null while it waits.</summary>
    public DateTime? FailedAt { get; set; }
    /// <summary>What the mail server said the last time.</summary>
    public string? LastError { get; set; }
    /// <summary>The mail server could not be used the last time, or nothing was tried in time: not a problem of this email.</summary>
    public bool BlockedByServer { get; set; }
}

/// <summary>An email for someone, and what it tells about.</summary>
public record Notice(Guid RecipientId, EmailMessage Message, Guid? TaskId = null, Guid? ProjectId = null, Guid? TokenId = null);

/// <summary>
/// Puts notifications in the database, where they wait until they are sent, also across a restart, and wakes the
/// <see cref="NotificationWorker"/> for them. A failure to send never undoes the action they tell about.
/// </summary>
public class NotificationQueue
{
    private readonly SemaphoreSlim _signal = new(0, 1);
    private int _resumed;

    /// <summary>
    /// Writes them at once, in the transaction of <paramref name="db"/> if it has one, and leaves its unsaved changes
    /// alone; if that fails, the transaction can still be kept without them. Not cancelled with the request: closing the page must not lose an email.
    /// </summary>
    public async Task AddAsync(TaskelDbContext db, params IReadOnlyCollection<Notice> notices)
    {
        if (db.Database.CurrentTransaction is not { } transaction)
        {
            await InsertAsync(db, notices);
        }
        else
        {
            const string before = "before_notices";
            await transaction.CreateSavepointAsync(before);
            try
            {
                await InsertAsync(db, notices);
            }
            catch
            {
                await transaction.RollbackToSavepointAsync(before);
                throw;
            }
            await transaction.ReleaseSavepointAsync(before);
        }
        if (notices.Count > 0) Wake();
    }

    private static async Task InsertAsync(TaskelDbContext db, IReadOnlyCollection<Notice> notices)
    {
        foreach (var (recipientId, message, taskId, projectId, tokenId) in notices)
        {
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO outgoing_emails
                     ("CreatedAt", "RecipientId", "TaskId", "ProjectId", "TokenId", "Subject", "Body", "HtmlBody", "Attempts", "NextAttemptAt", "GiveUpAt", "BlockedByServer")
                 VALUES ({now}, {recipientId}, {taskId}, {projectId}, {tokenId}, {message.Subject}, {message.Body}, {message.HtmlBody}, 0, {now},
                         {now + NotificationSender.GiveUpAfter}, false)
                 """, CancellationToken.None);
        }
    }

    /// <summary>Something may be waiting: look now.</summary>
    public void Wake()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already awake.
        }
    }

    /// <summary>The mail server's settings changed: try again now, even after it failed.</summary>
    public void Resume()
    {
        Interlocked.Exchange(ref _resumed, 1);
        Wake();
    }

    /// <summary>Whether <see cref="Resume"/> was called since the last time this was asked.</summary>
    public bool TakeResumed() => Interlocked.Exchange(ref _resumed, 0) == 1;

    /// <summary>Waits until something may be waiting, or for <paramref name="atMost"/>.</summary>
    public Task WaitAsync(TimeSpan atMost, CancellationToken ct) => _signal.WaitAsync(atMost, ct);
}

/// <summary>What became of the next notification.</summary>
public enum SendOutcome
{
    /// <summary>None is due.</summary>
    Nothing,
    Sent,
    /// <summary>No longer wanted, so not sent.</summary>
    Dropped,
    /// <summary>The mail server works, but did not take this one.</summary>
    NotTaken,
    /// <summary>The mail server could not be used at all.</summary>
    ServerFailed
}

/// <summary>Sends the notifications waiting in the database, retries them, and gives up on them.</summary>
public class NotificationSender(
    TaskelDbContext db, IEmailSender sender, IntegrationSettings settings, ITaskRepository tasks, ILogger<NotificationSender> logger)
{
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);
    /// <summary>How long one that was given up stays in the database.</summary>
    public static readonly TimeSpan KeepFailed = TimeSpan.FromDays(7);
    /// <summary>After this long without a working mail server, administrators are warned.</summary>
    public static readonly TimeSpan StuckAfter = TimeSpan.FromHours(1);
    /// <summary>How many of the given up are listed; the rest are counted.</summary>
    public const int MaxListed = 100;
    private static readonly TimeSpan SendTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    /// <summary>How long to wait after the given number of failed attempts.</summary>
    public static TimeSpan DelayAfter(int attempts) => TimeSpan.FromMinutes(attempts switch { <= 1 => 1, 2 => 5, 3 => 15, _ => 60 });

    /// <summary>Sends the notification that waited longest, if one is due.</summary>
    public async Task<SendOutcome> SendNextAsync(DateTime utcNow, CancellationToken ct = default)
    {
        // With no mail server set, they wait for one until they are too old.
        if (!settings.Notifications.Enabled || !settings.Smtp.IsConfigured) return SendOutcome.Nothing;
        if (await TakeAsync(utcNow, ct) is not { } email) return SendOutcome.Nothing;

        try
        {
            if (await AddressAsync(email, ct) is not { } address)
            {
                await DeleteAsync(email);
                return SendOutcome.Dropped;
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(SendTimeout);
            await sender.SendAsync(new EmailMessage(address, email.Subject, email.Body, email.HtmlBody), timeout.Token);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Taskel is stopping: the next start sends it right away.
            await PutBackAsync(email, utcNow);
            throw;
        }
        catch (EmailNotConfiguredException)
        {
            await PutBackAsync(email, utcNow);
            return SendOutcome.Nothing;
        }
        catch (EmailSendException ex)
        {
            // Already logged by the sender.
            await FailedAsync(email, utcNow, ex, ex.Failure);
            return ex.Failure == EmailFailure.Server ? SendOutcome.ServerFailed : SendOutcome.NotTaken;
        }
        catch (OperationCanceledException ex)
        {
            logger.LogError("Sending a notification took longer than {Timeout}", SendTimeout);
            await FailedAsync(email, utcNow, new TimeoutException("The mail server did not answer in time.", ex), EmailFailure.Server);
            return SendOutcome.ServerFailed;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Sending a notification failed");
            await FailedAsync(email, utcNow, ex, EmailFailure.Temporary);
            return SendOutcome.NotTaken;
        }
        await DeleteAsync(email);
        return SendOutcome.Sent;
    }

    /// <summary>
    /// Gives up on those that waited too long, and deletes those given up a week ago, those about a task or project
    /// that is gone or a token that is not about to expire any more and, when notifications were turned off, all that wait.
    /// </summary>
    public async Task TidyAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var waiting = db.OutgoingEmails.Where(e => e.FailedAt == null && (e.LeasedUntil == null || e.LeasedUntil < utcNow));
        if (!settings.Notifications.Enabled) await waiting.ExecuteDeleteAsync(ct);
        var expired = await waiting.Where(e => e.GiveUpAt <= utcNow).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.FailedAt, utcNow)
            .SetProperty(e => e.BlockedByServer, e => e.BlockedByServer || e.Attempts == 0), ct);
        if (expired > 0) logger.LogWarning("{Count} notifications could not be sent in time and were given up", expired);

        await db.OutgoingEmails.Where(e => e.FailedAt < utcNow - KeepFailed).ExecuteDeleteAsync(ct);
        await db.OutgoingEmails
            .Where(e => (e.TaskId != null && !db.Tasks.Any(t => t.Id == e.TaskId))
                        || (e.ProjectId != null && !db.Projects.Any(p => p.Id == e.ProjectId))
                        || (e.TokenId != null && !db.ApiTokens.Any(t => t.Id == e.TokenId && t.WarnedDays != null)))
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>Makes all that wait due now, after the mail server's settings changed.</summary>
    public Task RetryWaitingAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return db.OutgoingEmails.Where(e => e.FailedAt == null && e.NextAttemptAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, now), ct);
    }

    /// <summary>
    /// What an administrator is told: how many wait, whether they are stuck, and which were given up. An email is told
    /// by its recipient, never by its subject or text, which are those of a task.
    /// </summary>
    public async Task<OutgoingEmailsResponse> StatusAsync(DateTime utcNow, CancellationToken ct = default)
    {
        var waiting = db.OutgoingEmails.AsNoTracking().Where(e => e.FailedAt == null);
        var failed = db.OutgoingEmails.AsNoTracking().Where(e => e.FailedAt != null);
        var stuckBefore = utcNow + GiveUpAfter - StuckAfter;
        var last = await waiting.Where(e => e.LastError != null).OrderByDescending(e => e.NextAttemptAt)
            .Select(e => e.LastError).FirstOrDefaultAsync(ct);
        var list = await (from e in failed
                          join u in db.Users on e.RecipientId equals u.Id
                          orderby e.FailedAt descending, e.Id descending
                          select new FailedEmailResponse(e.Id, u.DisplayName ?? u.Email, u.Email, e.CreatedAt, e.FailedAt!.Value, e.LastError))
            .Take(MaxListed).ToListAsync(ct);
        return new OutgoingEmailsResponse(
            settings.Notifications.Enabled && settings.Smtp.IsConfigured,
            await waiting.CountAsync(ct),
            settings.Notifications.Enabled
                && await waiting.AnyAsync(e => e.GiveUpAt < stuckBefore && (e.BlockedByServer || e.Attempts == 0), ct),
            last,
            await failed.CountAsync(ct),
            await failed.CountAsync(e => e.BlockedByServer, ct),
            list);
    }

    /// <summary>
    /// Gives emails that were given up another day, starting now; <paramref name="ids"/> null means all of them, and
    /// those that wait are due now too.
    /// </summary>
    public async Task RetryAsync(IReadOnlyCollection<long>? ids, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await Failed(ids).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.FailedAt, (DateTime?)null)
            .SetProperty(e => e.Attempts, 0)
            .SetProperty(e => e.BlockedByServer, false)
            .SetProperty(e => e.NextAttemptAt, now)
            .SetProperty(e => e.GiveUpAt, now + GiveUpAfter), ct);
        if (ids is null) await RetryWaitingAsync(ct);
    }

    /// <summary>Deletes emails that were given up; <paramref name="ids"/> null means all of them. Those that wait stay.</summary>
    public Task DiscardAsync(IReadOnlyCollection<long>? ids, CancellationToken ct = default) => Failed(ids).ExecuteDeleteAsync(ct);

    private IQueryable<OutgoingEmail> Failed(IReadOnlyCollection<long>? ids) =>
        db.OutgoingEmails.Where(e => e.FailedAt != null && (ids == null || ids.Contains(e.Id)));

    /// <summary>Takes the next one due for this server; another server passes over it.</summary>
    private async Task<OutgoingEmail?> TakeAsync(DateTime utcNow, CancellationToken ct)
    {
        var taken = await db.OutgoingEmails.FromSql(
            $"""
             UPDATE outgoing_emails SET "Attempts" = "Attempts" + 1, "LeasedUntil" = {utcNow + Lease}
             WHERE "Id" = (
                 SELECT "Id" FROM outgoing_emails
                 WHERE "FailedAt" IS NULL AND "NextAttemptAt" <= {utcNow} AND "GiveUpAt" > {utcNow}
                       AND ("LeasedUntil" IS NULL OR "LeasedUntil" < {utcNow})
                 ORDER BY "NextAttemptAt", "Id" LIMIT 1
                 FOR UPDATE SKIP LOCKED)
             RETURNING *
             """).AsNoTracking().ToListAsync(ct);
        return taken.SingleOrDefault();
    }

    /// <summary>
    /// The person's address, if the email still concerns them: they are here, want notifications, and can still open
    /// what it tells about. Null otherwise. Asked again before every attempt, as much can change in a day.
    /// </summary>
    private async Task<string?> AddressAsync(OutgoingEmail email, CancellationToken ct)
    {
        var address = await db.Users.Where(u => u.Id == email.RecipientId && u.LeftAt == null && u.EmailNotifications)
            .Select(u => u.Email).FirstOrDefaultAsync(ct);
        if (address is null) return null;
        if (email.TaskId is { } taskId && !await tasks.CanOpenAsync(email.RecipientId, taskId, ct)) return null;
        if (email.ProjectId is { } projectId && !(await ProjectMoves.PeopleAsync(db, projectId, ct)).Contains(email.RecipientId)) return null;
        // Extending a token forgets that its owner was warned.
        if (email.TokenId is { } tokenId && !await db.ApiTokens.AnyAsync(t => t.Id == tokenId && t.WarnedDays != null, ct)) return null;
        return address;
    }

    // What happened to a message is written down even when Taskel is stopping: otherwise it would be sent twice.

    private Task DeleteAsync(OutgoingEmail email) =>
        db.OutgoingEmails.Where(e => e.Id == email.Id).ExecuteDeleteAsync(CancellationToken.None);

    private Task PutBackAsync(OutgoingEmail email, DateTime utcNow) =>
        db.OutgoingEmails.Where(e => e.Id == email.Id).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.Attempts, email.Attempts - 1)
            .SetProperty(e => e.NextAttemptAt, utcNow)
            .SetProperty(e => e.LeasedUntil, (DateTime?)null), CancellationToken.None);

    private async Task FailedAsync(OutgoingEmail email, DateTime utcNow, Exception error, EmailFailure failure)
    {
        var next = utcNow + DelayAfter(email.Attempts);
        var giveUp = failure == EmailFailure.Refused || next >= email.GiveUpAt;
        var reason = error.GetBaseException().Message.Replace("\0", "");
        if (reason.Length > OutgoingEmail.MaxErrorLength) reason = reason[..OutgoingEmail.MaxErrorLength];
        await db.OutgoingEmails.Where(e => e.Id == email.Id).ExecuteUpdateAsync(s => s
            .SetProperty(e => e.NextAttemptAt, next)
            .SetProperty(e => e.LeasedUntil, (DateTime?)null)
            .SetProperty(e => e.FailedAt, giveUp ? utcNow : null)
            .SetProperty(e => e.BlockedByServer, failure == EmailFailure.Server)
            .SetProperty(e => e.LastError, reason), CancellationToken.None);
        if (giveUp) logger.LogWarning("Notification {Id} was given up after {Attempts} attempts", email.Id, email.Attempts);
    }
}

/// <summary>
/// When to stop trying a mail server that does not work. A few failures in a row, on different messages, mean the
/// server itself: the rest wait instead of each running into its timeout, and one at a time tries it again.
/// </summary>
public class ServerPause
{
    public const int FailuresBeforePause = 3;

    private int _failures;
    private DateTime _until = DateTime.MinValue;

    public TimeSpan LeftAt(DateTime utcNow) => _until > utcNow ? _until - utcNow : TimeSpan.Zero;

    public void Record(SendOutcome outcome, DateTime utcNow)
    {
        if (outcome is SendOutcome.Sent or SendOutcome.NotTaken) Clear();
        if (outcome != SendOutcome.ServerFailed) return;
        _failures++;
        if (_failures < FailuresBeforePause) return;
        _until = utcNow.AddMinutes((_failures - FailuresBeforePause) switch { 0 => 1, 1 => 5, _ => 15 });
    }

    public void Clear()
    {
        _failures = 0;
        _until = DateTime.MinValue;
    }
}

/// <summary>Sends the waiting notifications, one at a time, in the background.</summary>
public class NotificationWorker(NotificationQueue queue, IServiceScopeFactory scopes, ILogger<NotificationWorker> logger) : BackgroundService
{
    /// <summary>How often to look for those due again, or added by another server.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TidyEvery = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pause = new ServerPause();
        var tidyAt = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = LookEvery;
            try
            {
                if (queue.TakeResumed()) pause.Clear();
                await using var scope = scopes.CreateAsyncScope();
                var sender = scope.ServiceProvider.GetRequiredService<NotificationSender>();
                if (DateTime.UtcNow >= tidyAt)
                {
                    await sender.TidyAsync(DateTime.UtcNow, stoppingToken);
                    tidyAt = DateTime.UtcNow + TidyEvery;
                }
                var left = pause.LeftAt(DateTime.UtcNow);
                if (left == TimeSpan.Zero)
                {
                    var outcome = await sender.SendNextAsync(DateTime.UtcNow, stoppingToken);
                    pause.Record(outcome, DateTime.UtcNow);
                    if (outcome != SendOutcome.Nothing) continue;
                }
                else if (left < wait) wait = left;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "The waiting notifications could not be read; they are tried again shortly");
            }
            await queue.WaitAsync(wait, stoppingToken);
        }
    }
}
