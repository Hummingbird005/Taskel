using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Audit;

/// <summary>
/// Writes the audit log through the same context, and so in the same save, as what it records: both are kept or
/// neither. Changes to accounts and API tokens are found in the save itself, like
/// <see cref="TaskDepartments"/>, so no path that makes them can forget to record them. Everything else is recorded
/// with <see cref="Add"/>, before the save. A bulk write (<c>ExecuteUpdate</c>, <c>ExecuteDelete</c>) is not seen
/// here: do not use one on accounts' audited fields or on tokens.
/// </summary>
public sealed class AuditTrail(TaskelDbContext db, IServiceProvider? services)
{
    private const int MaxValueLength = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Set while accounts are brought in step with a provider (<see cref="AuditVia"/>): the changes found in the
    /// saves are then the system's, whoever's request they happen in.
    /// </summary>
    public string? Following { get; set; }

    /// <summary>Records something in the next save.</summary>
    /// <param name="by">Who did it, when it is not the signed-in person: the one signing in.</param>
    public void Add(string action, AuditResult result = AuditResult.Succeeded, string? reason = null, string? via = null,
        string? targetType = null, Guid? targetId = null, string? targetName = null,
        IReadOnlyCollection<AuditChange>? changes = null, User? by = null)
    {
        var (actor, actorId, actorName) = by is not null ? (AuditActor.Person, by.Id, NameOf(by)) : CurrentActor();
        db.AuditEntries.Add(Entry(action, result, reason, via, targetType, targetId, targetName, changes, actor, actorId, actorName));
    }

    /// <summary>Records a sign-in, successful or not, of a known account; or of none, when <paramref name="user"/> is null.</summary>
    /// <param name="claimedName">Who a trusted provider says it is, when there is no account. Never what was typed: people
    /// type passwords in the wrong field.</param>
    public void AddSignIn(string via, User? user, AuditResult result = AuditResult.Succeeded, string? reason = null, string? claimedName = null)
    {
        var succeeded = result == AuditResult.Succeeded;
        db.AuditEntries.Add(Entry(AuditActions.SignIn, result, reason, via,
            AuditTargets.Account, user?.Id, user is null ? claimedName : NameOf(user), null,
            succeeded ? AuditActor.Person : AuditActor.Anonymous,
            succeeded ? user!.Id : null, succeeded ? NameOf(user!) : null));
    }

    public static string NameOf(User user) => NameOf(user.DisplayName, user.Email);

    private static string NameOf(string? displayName, string email) =>
        string.IsNullOrWhiteSpace(displayName) || displayName == email ? email : $"{displayName} ({email})";

    /// <summary>Whether a save would need entries, or has some: such a save must go through <see cref="PrepareAsync"/>.</summary>
    public bool HasWork() => db.ChangeTracker.Entries().Any(e =>
        e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is AuditEntry or ApiToken);

    /// <summary>
    /// Before a save: records the changes to accounts and tokens in it, and completes the names. Returns the entries
    /// it added, to be dropped if the save fails (they would be added again by the next one).
    /// </summary>
    public async Task<List<AuditEntry>> PrepareAsync(CancellationToken ct)
    {
        if (db.ChangeTracker.Entries<AuditEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit entries are never changed or deleted.");

        var found = new List<AuditEntry>();
        foreach (var entry in db.ChangeTracker.Entries<User>().ToList()) found.AddRange(OfAccount(entry));
        foreach (var entry in db.ChangeTracker.Entries<ApiToken>().ToList())
        {
            if (await OfTokenAsync(entry, ct) is { } token) found.Add(token);
        }
        db.AuditEntries.AddRange(found);

        foreach (var entry in db.ChangeTracker.Entries<AuditEntry>()
                     .Where(e => e.State == EntityState.Added && e.Entity is { ActorId: not null, ActorName: null })
                     .Select(e => e.Entity).ToList())
        {
            entry.ActorName = await NameOfAsync(entry.ActorId!.Value, ct);
        }
        return found;
    }

    /// <summary>After a save that failed.</summary>
    public void Drop(List<AuditEntry> prepared)
    {
        foreach (var entry in prepared) db.Entry(entry).State = EntityState.Detached;
    }

    private IEnumerable<AuditEntry> OfAccount(EntityEntry<User> entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified)) yield break;
        var user = entry.Entity;
        var isNew = entry.State == EntityState.Added;

        AuditEntry Record(string action, IReadOnlyCollection<AuditChange>? changes)
        {
            var (actor, actorId, actorName) = CurrentActor();
            // Someone creating their own account.
            if (isNew && actor == AuditActor.Anonymous) (actor, actorId, actorName) = (AuditActor.Person, user.Id, NameOf(user));
            return Entry(action, AuditResult.Succeeded, null, Following, AuditTargets.Account, user.Id, NameOf(user), changes,
                actor, actorId, actorName);
        }

        var changes = new List<AuditChange>();
        void Compare(string field, string? from, string? to)
        {
            if (isNew) from = null;
            if (from != to) changes.Add(new AuditChange(field, from, to));
        }
        T Old<T>(System.Linq.Expressions.Expression<Func<User, T>> property) => entry.Property(property).OriginalValue;

        Compare("email", Old(u => u.Email), user.Email);
        Compare("name", Old(u => u.DisplayName), user.DisplayName);
        Compare("role", Text(Old(u => u.Role)), Text(user.Role));
        Compare("department", Old(u => u.Department), user.Department);
        // A new account without the right has nothing to say about it.
        Compare("canManageProjects", Text(Old(u => u.CanManageProjects)),
            isNew && !user.CanManageProjects ? null : Text(user.CanManageProjects));
        Compare("signInWith", Provider(Old(u => u.DirectoryId), Old(u => u.KeycloakSubject)), Provider(user.DirectoryId, user.KeycloakSubject));

        if (isNew)
        {
            yield return Record(AuditActions.AccountCreated, changes);
            yield break;
        }
        var left = Old(u => u.LeftAt);
        if (left is not null && user.LeftAt is null) yield return Record(AuditActions.AccountReactivated, null);
        if (changes.Count > 0) yield return Record(AuditActions.AccountUpdated, changes);
        if (left is null && user.LeftAt is not null) yield return Record(AuditActions.AccountLeft, null);
    }

    private async Task<AuditEntry?> OfTokenAsync(EntityEntry<ApiToken> entry, CancellationToken ct)
    {
        var action = entry.State switch
        {
            EntityState.Added => AuditActions.TokenCreated,
            EntityState.Deleted => AuditActions.TokenRevoked,
            _ => null
        };
        if (action is null) return null;
        var token = entry.Entity;
        var owner = await NameOfAsync(token.UserId, ct);
        var change = action == AuditActions.TokenCreated ? new AuditChange("owner", To: owner) : new AuditChange("owner", From: owner);
        var (actor, actorId, actorName) = CurrentActor();
        return Entry(action, AuditResult.Succeeded, null, Following, AuditTargets.Token, token.Id, token.Name, [change], actor, actorId, actorName);
    }

    private AuditEntry Entry(string action, AuditResult result, string? reason, string? via, string? targetType, Guid? targetId,
        string? targetName, IReadOnlyCollection<AuditChange>? changes, AuditActor actor, Guid? actorId, string? actorName) => new()
    {
        Actor = actor,
        ActorId = actorId,
        ActorName = Cut(actorName, AuditEntry.MaxNameLength),
        Action = action,
        Result = result,
        Reason = reason,
        Via = via,
        TargetType = targetType,
        TargetId = targetId,
        TargetName = Cut(targetName, AuditEntry.MaxNameLength),
        Changes = changes is not { Count: > 0 } ? null : JsonSerializer.Serialize(
            changes.Select(c => c with { From = Cut(c.From, MaxValueLength), To = Cut(c.To, MaxValueLength) }), Json),
        IpAddress = Address(Http?.Connection.RemoteIpAddress)
    };

    public static IReadOnlyList<AuditChange> ReadChanges(string? changes) =>
        changes is null ? [] : JsonSerializer.Deserialize<List<AuditChange>>(changes, Json) ?? [];

    private HttpContext? Http => (services?.GetService(typeof(IHttpContextAccessor)) as IHttpContextAccessor)?.HttpContext;

    private (AuditActor Actor, Guid? Id, string? Name) CurrentActor()
    {
        if (Following is not null || Http is not { } http) return (AuditActor.System, null, null);
        return http.User.Identity?.IsAuthenticated == true && Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? (AuditActor.Person, id, null)
            : (AuditActor.Anonymous, null, null);
    }

    private async Task<string?> NameOfAsync(Guid userId, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<User>().FirstOrDefault(e => e.Entity.Id == userId)?.Entity;
        if (tracked is not null) return NameOf(tracked);
        var read = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.DisplayName, u.Email }).FirstOrDefaultAsync(ct);
        return read is null ? null : Cut(NameOf(read.DisplayName, read.Email), AuditEntry.MaxNameLength);
    }

    private static string? Address(IPAddress? address) =>
        address is null ? null : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();

    private static string Provider(string? directoryId, string? keycloakSubject) =>
        directoryId is not null ? AuditVia.Directory : keycloakSubject is not null ? AuditVia.Keycloak : AuditVia.Local;

    private static string Text(UserRole role) => role.ToString().ToLowerInvariant();
    private static string Text(bool value) => value ? "true" : "false";
    private static string? Cut(string? text, int length) => text is null || text.Length <= length ? text : text[..(length - 1)] + "…";
}
