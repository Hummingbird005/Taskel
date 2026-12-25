namespace Taskel.Api.Audit;

/// <summary>Who did what an entry records.</summary>
public enum AuditActor
{
    /// <summary>Taskel itself: the directory sync, an account brought in step with Active Directory or Keycloak, sample data.</summary>
    System,
    /// <summary>A person with an account: <see cref="AuditEntry.ActorId"/>.</summary>
    Person,
    /// <summary>Someone not signed in, e.g. a failed sign-in: what they claim to be is only the entry's target.</summary>
    Anonymous
}

public enum AuditResult
{
    Succeeded,
    /// <summary>It was tried and did not work: a wrong password, a directory that does not answer.</summary>
    Failed,
    /// <summary>Taskel did not allow it: a deactivated account, a sync above its safety limit.</summary>
    Refused
}

/// <summary>What an entry records. Stored as text: a published value is never renamed.</summary>
public static class AuditActions
{
    public const string SignIn = "sign-in";
    public const string SignOut = "sign-out";
    public const string AccountCreated = "account.created";
    /// <summary>A manager or an administrator set or changed someone's leave. One's own is not recorded.</summary>
    public const string AbsenceSet = "absence.set";
    public const string AbsenceEnded = "absence.ended";
    public const string AccountUpdated = "account.updated";
    public const string AccountLeft = "account.left";
    public const string AccountReactivated = "account.reactivated";
    public const string SettingsUpdated = "settings.updated";
    public const string SettingsReset = "settings.reset";
    public const string DirectorySynced = "directory.synced";
    public const string KeycloakImported = "keycloak.imported";
    /// <summary>Asked for by an administrator; the daily ones are not recorded.</summary>
    public const string BackupStarted = "backup.started";
    public const string TokenCreated = "token.created";
    public const string TokenRevoked = "token.revoked";
    public const string TokenExtended = "token.extended";
    /// <summary>Deleted by Taskel some time after it expired.</summary>
    public const string TokenExpired = "token.expired";
    public const string FileAdded = "file.added";
    public const string FileDownloaded = "file.downloaded";
    /// <summary>A PDF or a picture shown in Taskel, without being saved.</summary>
    public const string FileOpened = "file.opened";
    public const string FileDeleted = "file.deleted";
    public const string ProjectCreated = "project.created";
    public const string ProjectUpdated = "project.updated";
    public const string ProjectClosed = "project.closed";
    public const string ProjectReopened = "project.reopened";
    public const string ProjectMemberReplaced = "project.member-replaced";
    public const string ProjectDeleted = "project.deleted";
    public const string ProjectExported = "project.exported";
    public const string GroupCreated = "group.created";
    public const string GroupUpdated = "group.updated";
    public const string GroupDeleted = "group.deleted";
    public const string TasksReassigned = "task.reassigned";
    public const string TaskCreatorChanged = "task.creator-changed";
    public const string TaskDeleted = "task.deleted";
    /// <summary>The log itself was exported.</summary>
    public const string LogExported = "audit.exported";
    /// <summary>Entries older than the retention period were deleted (<see cref="AuditRetention"/>).</summary>
    public const string LogCleaned = "audit.cleaned";
}

public static class AuditTargets
{
    public const string Account = "account";
    public const string Settings = "settings";
    public const string Token = "token";
    public const string File = "file";
    public const string Project = "project";
    public const string Group = "group";
    /// <summary>Tasks are never named: a title is text of the task.</summary>
    public const string Task = "task";
    public const string Log = "audit-log";
}

/// <summary>Which way something came in: how the person signed in, or the provider an automatic change follows.</summary>
public static class AuditVia
{
    public const string Local = "local";
    public const string Directory = "directory";
    public const string Keycloak = "keycloak";
}

/// <summary>
/// One line of the audit log. Written once, in the same save as what it records, and never changed by the application
/// (<see cref="AuditTrail"/>), which deletes it only when it is older than the retention period
/// (<see cref="AuditRetention"/>). Ids are plain values, not foreign keys, and names are copied, so an entry
/// stays readable whatever happens to the account. Never holds a password, a token, another secret, or the text of
/// a task or message.
/// </summary>
public class AuditEntry
{
    public const int MaxNameLength = 520;

    /// <summary>Given by the database, in order.</summary>
    public long Id { get; init; }
    public DateTime At { get; init; } = DateTime.UtcNow;
    public AuditActor Actor { get; init; }
    public Guid? ActorId { get; init; }
    /// <summary>The person's name and email as they were then; null unless <see cref="Actor"/> is a person.</summary>
    public string? ActorName { get; set; }
    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public string Action { get; init; } = string.Empty;
    public AuditResult Result { get; init; }
    /// <summary>Why it failed or was refused, as a code, e.g. <c>wrong-password</c>.</summary>
    public string? Reason { get; init; }
    /// <summary>One of <see cref="AuditVia"/>, or null.</summary>
    public string? Via { get; init; }
    /// <summary>One of <see cref="AuditTargets"/>, or null.</summary>
    public string? TargetType { get; init; }
    public Guid? TargetId { get; init; }
    public string? TargetName { get; init; }
    /// <summary>What changed, as a JSON list of <see cref="AuditChange"/>; null when there is nothing to list.</summary>
    public string? Changes { get; init; }
    /// <summary>The address the request came from; null when there was no request.</summary>
    public string? IpAddress { get; init; }
    /// <summary>
    /// The names, the address and the changed values, lower-cased and without diacritics, for searching. Computed and
    /// stored by PostgreSQL (see <c>TaskelDbContext</c>); never set in code.
    /// </summary>
    public string SearchText { get; private set; } = string.Empty;
}

/// <summary>One changed value. For a secret, or a text of its own such as a description, neither value is given: only that it was changed or removed.</summary>
/// <param name="Secret">"changed" or "removed" for a secret, otherwise null.</param>
public record AuditChange(string Field, string? From = null, string? To = null, string? Secret = null)
{
    public static AuditChange OfSecret(string field, bool removed) => new(field, Secret: removed ? "removed" : "changed");
}
