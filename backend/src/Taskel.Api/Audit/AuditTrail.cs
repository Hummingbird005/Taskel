using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Taskel.Api.Attachments;
using Taskel.Api.Auth;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Audit;

/// <summary>
/// Writes the audit log through the same context, and so in the same save, as what it records: both are kept or
/// neither. Changes to accounts, API tokens, groups and projects, and deleted tasks, are found in the save itself, like
/// <see cref="TaskDepartments"/>, so no path that makes them can forget to record them. Everything else is recorded
/// with <see cref="Add"/>, before the save. A bulk write (<c>ExecuteUpdate</c>, <c>ExecuteDelete</c>) is not seen
/// here: do not use one on what it looks for, or record it apart, as
/// <see cref="DepartmentMoves"/> does.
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
        e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is AuditEntry or ApiToken or Group or GroupMember or Project or ProjectMember or ProjectGroup);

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
        found.AddRange(await OfGroupsAsync(ct));
        found.AddRange(await OfProjectsAsync(ct));
        found.AddRange(await OfDeletedTasksAsync(ct));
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
        Compare("isAdmin", Text(Old(u => u.IsAdmin)), isNew && !user.IsAdmin ? null : Text(user.IsAdmin));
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
        static string Day(DateTime? at) => at?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? "never";
        var token = entry.Entity;
        var action = entry.State switch
        {
            EntityState.Added => AuditActions.TokenCreated,
            EntityState.Modified when entry.Property(t => t.ExpiresAt).IsModified => AuditActions.TokenExtended,
            EntityState.Deleted when CurrentActor().Actor == AuditActor.System && TokenLifetime.IsLongExpired(token, DateTime.UtcNow)
                => AuditActions.TokenExpired,
            EntityState.Deleted => AuditActions.TokenRevoked,
            _ => null
        };
        if (action is null) return null;
        var changes = new List<AuditChange> { new("owner", To: await NameOfAsync(token.UserId, ct)) };
        if (action == AuditActions.TokenExtended)
            changes.Add(new AuditChange("expiresOn", Day(entry.Property(t => t.ExpiresAt).OriginalValue), Day(token.ExpiresAt)));
        else if (action != AuditActions.TokenRevoked)
            changes.Add(new AuditChange("expiresOn", To: Day(token.ExpiresAt)));
        var (actor, actorId, actorName) = CurrentActor();
        return Entry(action, AuditResult.Succeeded, null, Following, AuditTargets.Token, token.Id, token.Name, changes, actor, actorId, actorName);
    }

    // ---- Groups, projects and tasks ----

    private AuditEntry Change(string action, string targetType, Guid targetId, string? targetName, List<AuditChange> changes)
    {
        var (actor, actorId, actorName) = CurrentActor();
        return Entry(action, AuditResult.Succeeded, null, Following, targetType, targetId, targetName, changes, actor, actorId, actorName);
    }

    /// <summary>The groups created, renamed or deleted in the save, and those whose members change.</summary>
    private async Task<List<AuditEntry>> OfGroupsAsync(CancellationToken ct)
    {
        var groups = db.ChangeTracker.Entries<Group>().ToDictionary(e => e.Entity.Id);
        var members = Joined<GroupMember>(m => m.GroupId, m => m.UserId);
        var ids = groups.Values
            .Where(e => e.State is EntityState.Added or EntityState.Deleted || Differs(e, g => g.Name)).Select(e => e.Entity.Id)
            .Union(members.Select(m => m.Of)).ToList();
        if (ids.Count == 0) return [];

        var people = await NamesOfAsync(members.Select(m => m.Id), ct);
        var untracked = ids.Where(id => !groups.ContainsKey(id)).ToList();
        var names = untracked.Count == 0 ? [] : await db.Groups.Where(g => untracked.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var found = new List<AuditEntry>();
        foreach (var id in ids)
        {
            var group = groups.GetValueOrDefault(id);
            var name = group?.Entity.Name ?? names.GetValueOrDefault(id);
            if (group?.State == EntityState.Deleted)
            {
                found.Add(Change(AuditActions.GroupDeleted, AuditTargets.Group, id, name, []));
                continue;
            }
            var isNew = group?.State == EntityState.Added;
            var changes = new List<AuditChange>();
            if (!isNew && group is not null) Compare(changes, group, "name", g => g.Name);
            AddJoined(changes, members, id, people, isNew ? "members" : "membersAdded", "membersRemoved");
            found.Add(Change(isNew ? AuditActions.GroupCreated : AuditActions.GroupUpdated, AuditTargets.Group, id, name, changes));
        }
        return found;
    }

    /// <summary>
    /// The projects created, changed, closed, reopened or deleted in the save. The description is only said to have
    /// changed. Replacing a member is recorded where it is done, as one step, and not again here.
    /// </summary>
    private async Task<List<AuditEntry>> OfProjectsAsync(CancellationToken ct)
    {
        var projects = db.ChangeTracker.Entries<Project>().ToDictionary(e => e.Entity.Id);
        var members = Joined<ProjectMember>(m => m.ProjectId, m => m.UserId);
        var groups = Joined<ProjectGroup>(g => g.ProjectId, g => g.GroupId);
        var ids = projects.Values.Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).Select(e => e.Entity.Id)
            .Union(members.Select(m => m.Of)).Union(groups.Select(g => g.Of)).ToList();
        if (ids.Count == 0) return [];

        var replaced = db.ChangeTracker.Entries<AuditEntry>()
            .Where(e => e.State == EntityState.Added && e.Entity.Action == AuditActions.ProjectMemberReplaced)
            .Select(e => e.Entity.TargetId).ToHashSet();
        var people = await NamesOfAsync(members.Select(m => m.Id)
            .Concat(projects.Values.SelectMany(e => new[] { e.Entity.LeadId, e.Property(p => p.LeadId).OriginalValue }).OfType<Guid>()), ct);
        var groupIds = groups.Select(g => g.Id).Distinct().ToList();
        var groupNames = groupIds.Count == 0 ? [] : await db.Groups.Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
        var untracked = ids.Where(id => !projects.ContainsKey(id)).ToList();
        var names = untracked.Count == 0 ? [] : await db.Projects.Where(p => untracked.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var found = new List<AuditEntry>();
        foreach (var id in ids)
        {
            var project = projects.GetValueOrDefault(id);
            var name = project?.Entity.Name ?? names.GetValueOrDefault(id);
            if (project?.State == EntityState.Deleted)
            {
                found.Add(Change(AuditActions.ProjectDeleted, AuditTargets.Project, id, name,
                    [new AuditChange("files", To: Text(await db.ProjectFiles.CountAsync(f => f.ProjectId == id, ct)))]));
                continue;
            }
            var isNew = project?.State == EntityState.Added;
            var changes = new List<AuditChange>();
            if (project is not null)
            {
                if (!isNew) Compare(changes, project, "name", p => p.Name);
                Compare(changes, project, "lead", p => p.LeadId, userId => userId is { } lead ? people.GetValueOrDefault(lead) : null);
                Compare(changes, project, "startDate", p => p.StartDate, Text);
                Compare(changes, project, "endDate", p => p.EndDate, Text);
                if (!isNew && Differs(project, p => p.Description))
                    changes.Add(AuditChange.OfSecret("description", removed: project.Entity.Description is null));
            }
            AddJoined(changes, members, id, people, isNew ? "members" : "membersAdded", "membersRemoved");
            AddJoined(changes, groups, id, groupNames, isNew ? "groups" : "groupsAdded", "groupsRemoved");

            if (isNew) found.Add(Change(AuditActions.ProjectCreated, AuditTargets.Project, id, name, changes));
            else if (changes.Count > 0 && !replaced.Contains(id)) found.Add(Change(AuditActions.ProjectUpdated, AuditTargets.Project, id, name, changes));
            if (!isNew && project is not null && Differs(project, p => p.Status))
            {
                found.Add(Change(project.Entity.Status == ProjectStatus.Closed ? AuditActions.ProjectClosed : AuditActions.ProjectReopened,
                    AuditTargets.Project, id, name, []));
            }
        }
        return found;
    }

    /// <summary>A deleted task is told by whose it was, not by its title, which is text of the task.</summary>
    private async Task<List<AuditEntry>> OfDeletedTasksAsync(CancellationToken ct)
    {
        var tasks = db.ChangeTracker.Entries<TaskItem>().Where(e => e.State == EntityState.Deleted).Select(e => e.Entity).ToList();
        if (tasks.Count == 0) return [];
        var people = await NamesOfAsync(tasks.SelectMany(t => new[] { t.UserId, t.AssigneeId }).OfType<Guid>(), ct);
        var found = new List<AuditEntry>();
        foreach (var task in tasks)
        {
            var changes = new List<AuditChange>();
            void Say(string field, string? value)
            {
                if (value is not null) changes.Add(new AuditChange(field, To: value));
            }
            Say("creator", people.GetValueOrDefault(task.UserId));
            Say("holder", task.AssigneeId is { } assignee ? people.GetValueOrDefault(assignee)
                : task.GroupId is { } group ? await db.Groups.Where(g => g.Id == group).Select(g => g.Name).FirstOrDefaultAsync(ct) : null);
            if (task.ProjectId is { } project) Say("project", await db.Projects.Where(p => p.Id == project).Select(p => p.Name).FirstOrDefaultAsync(ct));
            Say("createdOn", Text(DateOnly.FromDateTime(task.CreatedAt)));
            var files = await db.Attachments.CountAsync(a => a.TaskId == task.Id, ct);
            if (files > 0) Say("files", Text(files));
            found.Add(Change(AuditActions.TaskDeleted, AuditTargets.Task, task.Id, null, changes));
        }
        return found;
    }

    /// <summary>What a save adds to and removes from a list of people or groups.</summary>
    private List<(Guid Of, Guid Id, bool Added)> Joined<T>(Func<T, Guid> of, Func<T, Guid> id) where T : class =>
        db.ChangeTracker.Entries<T>().Where(e => e.State is EntityState.Added or EntityState.Deleted)
            .Select(e => (of(e.Entity), id(e.Entity), e.State == EntityState.Added)).ToList();

    private static void AddJoined(List<AuditChange> changes, List<(Guid Of, Guid Id, bool Added)> joined, Guid of,
        Dictionary<Guid, string> names, string added, string removed)
    {
        string? Those(bool isAdded) => List(joined.Where(j => j.Of == of && j.Added == isAdded).Select(j => names.GetValueOrDefault(j.Id) ?? "?"));
        if (Those(true) is { } came) changes.Add(new AuditChange(added, To: came));
        if (Those(false) is { } went) changes.Add(new AuditChange(removed, To: went));
    }

    private static void Compare<T, TValue>(List<AuditChange> changes, EntityEntry<T> entry, string field,
        System.Linq.Expressions.Expression<Func<T, TValue>> property, Func<TValue, string?>? text = null) where T : class
    {
        text ??= value => value?.ToString();
        var (from, to) = (entry.State == EntityState.Added ? null : text(entry.Property(property).OriginalValue), text(entry.Property(property).CurrentValue));
        if (from != to) changes.Add(new AuditChange(field, from, to));
    }

    private static bool Differs<T, TValue>(EntityEntry<T> entry, System.Linq.Expressions.Expression<Func<T, TValue>> property) where T : class =>
        entry.State == EntityState.Modified
        && !EqualityComparer<TValue>.Default.Equals(entry.Property(property).OriginalValue, entry.Property(property).CurrentValue);

    /// <summary>
    /// Names in one value, sorted, each once; null for none. A list too long for a value ends with how many more there are.
    /// </summary>
    public static string? List(IEnumerable<string> names)
    {
        var all = names.Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (all.Count == 0) return null;
        const int room = MaxValueLength - 30;
        var shown = new System.Text.StringBuilder(Cut(all[0], room));
        for (var i = 1; i < all.Count; i++)
        {
            if (shown.Length + 2 + all[i].Length > room) return $"{shown} și încă {all.Count - i}";
            shown.Append(", ").Append(all[i]);
        }
        return shown.ToString();
    }

    private async Task<Dictionary<Guid, string>> NamesOfAsync(IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.ToHashSet();
        var names = db.ChangeTracker.Entries<User>().Where(e => ids.Contains(e.Entity.Id)).ToDictionary(e => e.Entity.Id, e => NameOf(e.Entity));
        var rest = ids.Where(id => !names.ContainsKey(id)).ToList();
        if (rest.Count == 0) return names;
        foreach (var read in await db.Users.AsNoTracking().Where(u => rest.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName, u.Email }).ToListAsync(ct))
            names[read.Id] = NameOf(read.DisplayName, read.Email);
        return names;
    }

    // ---- Files ----

    /// <summary>Records something done with a file, in the next save.</summary>
    /// <param name="where">Where the file is: <see cref="OfTaskAsync"/>, or the project.</param>
    public void AddFile(string action, IStoredFile file, AuditChange where) =>
        Add(action, targetType: AuditTargets.File, targetId: file.Id, targetName: file.FileName, changes: [where]);

    /// <summary>Which task a file is on: told by its creator, as its title is text of the task.</summary>
    public async Task<AuditChange> OfTaskAsync(Guid creatorId, CancellationToken ct) => new("fileOfTask", To: await NameOfAsync(creatorId, ct));

    /// <summary>Whether the signed-in person's opening of this file was recorded in the last few minutes.</summary>
    public Task<bool> JustOpenedAsync(Guid fileId, CancellationToken ct)
    {
        var (_, person, _) = CurrentActor();
        var since = DateTime.UtcNow.AddMinutes(-10);
        return db.AuditEntries.AnyAsync(e => e.TargetId == fileId && e.At >= since && e.ActorId == person && e.Action == AuditActions.FileOpened, ct);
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
    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string? Text(DateOnly? day) => day?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    private static string Text(bool value) => value ? "true" : "false";
    private static string? Cut(string? text, int length) => text is null || text.Length <= length ? text : text[..(length - 1)] + "…";
}
