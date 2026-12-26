using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Integrations;
using Taskel.Api.Keycloak;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>A database of its own: the tests change server-wide settings and read the whole log.</summary>
public class AuditApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_audit");
}

/// <summary>The audit log: who did what, to what, from where; written with the change itself, and never a secret.</summary>
public class AuditTests(AuditApiFactory factory) : IClassFixture<AuditApiFactory>, IAsyncLifetime
{
    private const string LocalPassword = "test-password-123";
    private const string DomainPassword = "Domain-Pass-1";

    public Task InitializeAsync() => ResetAsync();
    public Task DisposeAsync() => ResetAsync();

    private async Task ResetAsync()
    {
        factory.Directory.Unavailable = false;
        using var scope = factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IntegrationSettings>();
        foreach (var kind in IntegrationKinds.All) await settings.ResetAsync(kind);
    }

    private Task<List<AuditEntry>> LogAsync() =>
        factory.InDbAsync(db => db.AuditEntries.AsNoTracking().OrderBy(e => e.Id).ToListAsync());

    /// <summary>What <paramref name="action"/> added to the log, in order.</summary>
    private async Task<List<AuditEntry>> RecordedAsync(Func<Task> action)
    {
        var last = (await LogAsync()).LastOrDefault()?.Id ?? 0;
        await action();
        return (await LogAsync()).Where(e => e.Id > last).ToList();
    }

    private static AuditChange? Change(AuditEntry entry, string field) =>
        AuditTrail.ReadChanges(entry.Changes).SingleOrDefault(c => c.Field == field);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostApiAsync("/api/auth/login", new LoginRequest(email, password));

    private Task<HttpResponseMessage> DirectoryLoginAsync(string username, string password) =>
        factory.CreateClient().PostApiAsync("/api/auth/login/directory", new DirectoryLoginRequest(username, password));

    // ---- Sign-in ----

    [Fact]
    public async Task Registering_Records_The_Account_And_The_Sign_In_As_The_Person()
    {
        UserResponse? user = null;
        var log = await RecordedAsync(async () => (_, user) = await factory.CreateUserAsync());

        Assert.Equal([AuditActions.AccountCreated, AuditActions.SignIn], log.Select(e => e.Action).Order());
        Assert.All(log, e =>
        {
            Assert.Equal((AuditActor.Person, user!.Id, user.Email), (e.Actor, e.ActorId!.Value, e.ActorName));
            Assert.Equal((AuditTargets.Account, (Guid?)user.Id), (e.TargetType, e.TargetId));
        });
        var created = log.Single(e => e.Action == AuditActions.AccountCreated);
        Assert.Equal(new AuditChange("role", null, "user"), Change(created, "role"));
        Assert.Equal(new AuditChange("signInWith", null, "local"), Change(created, "signInWith"));
    }

    [Fact]
    public async Task Local_Sign_Ins_Are_Recorded_Whether_They_Succeed_Or_Not()
    {
        var (_, user) = await factory.CreateUserAsync();
        var client = factory.CreateClient();
        const string mistyped = "My-Secret-Typed-In-The-Wrong-Field";

        var log = await RecordedAsync(async () =>
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, user.Email, "wrong")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, mistyped, "wrong")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, user.Email, LocalPassword)).StatusCode);
            (await client.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
            // Nobody is signed in any more: nothing to record.
            (await client.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        });

        Assert.Equal(4, log.Count);
        var (wrong, unknown, success, signOut) = (log[0], log[1], log[2], log[3]);
        Assert.Equal((AuditActions.SignIn, AuditResult.Failed, "wrong-password", AuditVia.Local), (wrong.Action, wrong.Result, wrong.Reason, wrong.Via));
        // Whoever typed the password is not known to be the person.
        Assert.Equal((AuditActor.Anonymous, (Guid?)null, (string?)null), (wrong.Actor, wrong.ActorId, wrong.ActorName));
        Assert.Equal((user.Id, user.Email), (wrong.TargetId!.Value, wrong.TargetName));
        Assert.Equal((AuditResult.Failed, "unknown-account", (Guid?)null, (string?)null), (unknown.Result, unknown.Reason, unknown.TargetId, unknown.TargetName));
        Assert.Equal((AuditResult.Succeeded, AuditActor.Person, (Guid?)user.Id), (success.Result, success.Actor, success.ActorId));
        Assert.Equal((AuditActions.SignOut, (Guid?)user.Id, user.Email), (signOut.Action, signOut.ActorId, signOut.ActorName));
    }

    [Fact]
    public async Task Directory_Sign_Ins_Are_Recorded_And_The_Account_Follows_As_The_System()
    {
        var username = $"u{Guid.NewGuid():N}"[..16];
        var account = factory.Directory.AddAccount(username, DomainPassword, displayName: "Ana Audit", department: "Vânzări");

        var first = await RecordedAsync(() => DirectoryLoginAsync(username, DomainPassword));
        Assert.Equal([AuditActions.AccountCreated, AuditActions.SignIn], first.Select(e => e.Action));
        Assert.Equal((AuditActor.System, AuditVia.Directory, (string?)null), (first[0].Actor, first[0].Via, first[0].ActorName));
        Assert.Equal("Vânzări", Change(first[0], "department")!.To);
        Assert.Equal((AuditActor.Person, $"Ana Audit ({account.Email})"), (first[1].Actor, first[1].ActorName));

        factory.Directory.Replace(username, DomainPassword, account with { Department = "Marketing" });
        var moved = await RecordedAsync(() => DirectoryLoginAsync(username, DomainPassword));
        Assert.Equal((AuditActions.AccountUpdated, AuditActor.System), (moved[0].Action, moved[0].Actor));
        Assert.Equal([new AuditChange("department", "Vânzări", "Marketing")], AuditTrail.ReadChanges(moved[0].Changes));

        var refused = await RecordedAsync(async () =>
        {
            await DirectoryLoginAsync("CORP\\" + username, "wrong");
            await DirectoryLoginAsync("nobody-by-this-name", "wrong");
            factory.Directory.Unavailable = true;
            await DirectoryLoginAsync(username, DomainPassword);
        });
        Assert.Equal(["wrong-credentials", "wrong-credentials", "directory-unavailable"], refused.Select(e => e.Reason));
        Assert.Equal([$"Ana Audit ({account.Email})", null, $"Ana Audit ({account.Email})"], refused.Select(e => e.TargetName));
        Assert.All(refused, e => Assert.Equal((AuditActor.Anonymous, AuditResult.Failed), (e.Actor, e.Result)));
    }

    [Fact]
    public async Task Keycloak_Sign_Ins_And_Imports_Are_Recorded()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var form = KeycloakForm with { RequiredRole = "taskel-user" };
        (await admin.PutApiAsync("/api/admin/integrations/keycloak", form)).EnsureSuccessStatusCode();
        var email = $"kc-{Guid.NewGuid():N}@example.com";

        var signIn = await RecordedAsync(() => KeycloakLoginAsync(email, "taskel-user"));
        Assert.Equal((AuditActions.AccountCreated, AuditActor.System, AuditVia.Keycloak), (signIn[0].Action, signIn[0].Actor, signIn[0].Via));
        var success = signIn[^1];
        Assert.Equal((AuditActions.SignIn, AuditResult.Succeeded, AuditVia.Keycloak, AuditActor.Person), (success.Action, success.Result, success.Via, success.Actor));

        var refused = Assert.Single(await RecordedAsync(() => KeycloakLoginAsync("other@example.com", "another-role")));
        Assert.Equal((AuditResult.Refused, "keycloak-role", "other@example.com", AuditActor.Anonymous),
            (refused.Result, refused.Reason, refused.TargetName, refused.Actor));

        factory.Keycloak.Users.Add(new { id = Guid.NewGuid().ToString(), username = "imported", email = $"imp-{Guid.NewGuid():N}@example.com", emailVerified = true, enabled = true, firstName = "Ion", lastName = "Import" });
        var import = await RecordedAsync(async () =>
            (await admin.PostAsync("/api/admin/integrations/keycloak/import", null)).EnsureSuccessStatusCode());
        factory.Keycloak.Users.Clear();
        Assert.Contains(import, e => e is { Action: AuditActions.AccountCreated, Actor: AuditActor.System });
        var run = import[^1];
        Assert.Equal((AuditActions.KeycloakImported, (Guid?)adminUser.Id), (run.Action, run.ActorId));
        Assert.Equal("1", Change(run, "created")!.To);
    }

    // ---- Accounts ----

    [Fact]
    public async Task What_An_Administrator_Changes_On_An_Account_Is_Recorded_With_Both_Values()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var (client, user) = await factory.CreateUserAsync();
        await factory.CreateTokenClientAsync(client, "Outlook birou");

        var updated = Assert.Single(await RecordedAsync(async () =>
        {
            var request = new UpdateUserRequest(UserRole.Manager, "Ofertare", true, IsAdmin: true);
            (await admin.PutApiAsync($"/api/admin/users/{user.Id}", request)).EnsureSuccessStatusCode();
            // The same again changes nothing.
            (await admin.PutApiAsync($"/api/admin/users/{user.Id}", request)).EnsureSuccessStatusCode();
        }));
        Assert.Equal((AuditActions.AccountUpdated, (Guid?)adminUser.Id, (Guid?)user.Id), (updated.Action, updated.ActorId, updated.TargetId));
        Assert.Equal(adminUser.Email, updated.ActorName);
        Assert.Equal(
            [new AuditChange("role", "user", "manager"), new AuditChange("department", null, "Ofertare"),
                new AuditChange("isAdmin", "false", "true"), new AuditChange("canManageProjects", "false", "true")],
            AuditTrail.ReadChanges(updated.Changes));

        var left = await RecordedAsync(async () =>
            (await admin.PostAsync($"/api/admin/users/{user.Id}/leave", null)).EnsureSuccessStatusCode());
        // Leaving revokes the person's API tokens.
        Assert.Equal([AuditActions.AccountLeft, AuditActions.TokenRevoked], left.Select(e => e.Action));
        Assert.All(left, e => Assert.Equal(adminUser.Id, e.ActorId));
        Assert.Equal(new AuditChange("owner", null, user.Email), Change(left[1], "owner"));

        var refused = Assert.Single(await RecordedAsync(() => LoginAsync(factory.CreateClient(), user.Email, LocalPassword)));
        Assert.Equal((AuditResult.Refused, "account-deactivated"), (refused.Result, refused.Reason));

        var back = Assert.Single(await RecordedAsync(async () =>
            (await admin.PostAsync($"/api/admin/users/{user.Id}/reactivate", null)).EnsureSuccessStatusCode()));
        Assert.Equal(AuditActions.AccountReactivated, back.Action);
    }

    [Fact]
    public async Task A_Persons_Own_Preferences_Are_Not_Recorded()
    {
        var (_, user) = await factory.CreateUserAsync();

        Assert.Empty(await RecordedAsync(() => factory.InDbAsync(async db =>
        {
            var row = await db.Users.SingleAsync(u => u.Id == user.Id);
            row.ShowDueAlert = false;
            row.EmailNotifications = false;
            return await db.SaveChangesAsync();
        })));
    }

    [Fact]
    public async Task An_Entry_Outlives_The_Account_It_Names()
    {
        var (_, user) = await factory.CreateUserAsync();
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == user.Id).ExecuteDeleteAsync());

        Assert.Contains(await LogAsync(), e => e.ActorId == user.Id && e.ActorName == user.Email);
    }

    // ---- API tokens ----

    [Fact]
    public async Task Creating_And_Revoking_A_Token_Is_Recorded_Without_The_Token()
    {
        var (client, user) = await factory.CreateUserAsync();
        CreatedApiTokenResponse? token = null;

        var log = await RecordedAsync(async () =>
        {
            (_, token) = await factory.CreateTokenClientAsync(client, "Outlook acasă");
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/auth/tokens/{token.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/auth/tokens/{token.Id}")).StatusCode);
        });

        Assert.Equal([AuditActions.TokenCreated, AuditActions.TokenRevoked], log.Select(e => e.Action));
        Assert.All(log, e => Assert.Equal((user.Id, "Outlook acasă", token!.Id), (e.ActorId!.Value, e.TargetName, e.TargetId!.Value)));
    }

    // ---- Settings ----

    [Fact]
    public async Task Settings_Record_The_Fields_That_Changed_And_Only_That_A_Secret_Did()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();

        var saved = Assert.Single(await RecordedAsync(async () =>
            (await admin.PutApiAsync("/api/admin/integrations/email", EmailForm)).EnsureSuccessStatusCode()));
        Assert.Equal((AuditActions.SettingsUpdated, "email", (Guid?)adminUser.Id), (saved.Action, saved.TargetName, saved.ActorId));
        Assert.Equal(new AuditChange("smtp.host", "smtp.test.invalid", "smtp.saved.example"), Change(saved, "smtp.host"));
        Assert.Equal(new AuditChange("smtp.password", Secret: "changed"), Change(saved, "smtp.password"));
        Assert.Null(Change(saved, "smtp.isConfigured"));

        // The same form, with the password left as it is or typed again, changes nothing.
        Assert.Empty(await RecordedAsync(async () =>
        {
            (await admin.PutApiAsync("/api/admin/integrations/email", EmailForm with { Password = null })).EnsureSuccessStatusCode();
            (await admin.PutApiAsync("/api/admin/integrations/email", EmailForm)).EnsureSuccessStatusCode();
        }));

        // The configured password goes back to the configured server only.
        var back = EmailForm with { Host = "smtp.test.invalid", Port = 587, Password = "" };
        var removed = Assert.Single(await RecordedAsync(async () =>
            (await admin.PutApiAsync("/api/admin/integrations/email", back)).EnsureSuccessStatusCode()));
        Assert.Equal(
            [
                new AuditChange("smtp.host", "smtp.saved.example", "smtp.test.invalid"), new AuditChange("smtp.port", "2525", "587"),
                new AuditChange("smtp.password", Secret: "removed")
            ],
            AuditTrail.ReadChanges(removed.Changes));
        (await admin.PutApiAsync("/api/admin/integrations/email", EmailForm)).EnsureSuccessStatusCode();

        var reset = Assert.Single(await RecordedAsync(async () =>
        {
            (await admin.DeleteAsync("/api/admin/integrations/email")).EnsureSuccessStatusCode();
            // Nothing is saved any more.
            (await admin.DeleteAsync("/api/admin/integrations/email")).EnsureSuccessStatusCode();
        }));
        Assert.Equal(AuditActions.SettingsReset, reset.Action);
        Assert.Equal(new AuditChange("smtp.host", "smtp.saved.example", "smtp.test.invalid"), Change(reset, "smtp.host"));

        var limit = Assert.Single(await RecordedAsync(async () =>
            (await admin.PutApiAsync("/api/admin/settings/attachments", new UpdateAttachmentSettingsRequest(7))).EnsureSuccessStatusCode()));
        Assert.Equal(("attachments", "7"), (limit.TargetName, Change(limit, "maxFileSizeMb")!.To));
    }

    [Fact]
    public async Task A_Directory_Sync_Is_Recorded_For_Who_Started_It_And_Its_Changes_For_The_System()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var username = $"u{Guid.NewGuid():N}"[..16];
        var account = factory.Directory.AddAccount(username, DomainPassword, displayName: "Dan Sync", department: "Vânzări");
        await DirectoryLoginAsync(username, DomainPassword);
        (await admin.PutApiAsync("/api/admin/integrations/directory", DirectoryForm)).EnsureSuccessStatusCode();
        factory.Directory.Replace(username, DomainPassword, account with { Department = "Marketing" });

        var log = await RecordedAsync(async () =>
            (await admin.PostApiAsync("/api/admin/integrations/directory/sync", new DirectorySyncRequest(true))).EnsureSuccessStatusCode());

        var moved = log.Single(e => e.TargetName!.StartsWith("Dan Sync"));
        Assert.Equal((AuditActor.System, AuditVia.Directory, new AuditChange("department", "Vânzări", "Marketing")),
            (moved.Actor, moved.Via, Change(moved, "department")));
        Assert.Equal((AuditActions.DirectorySynced, AuditResult.Succeeded, (Guid?)adminUser.Id), (log[^1].Action, log[^1].Result, log[^1].ActorId));
        Assert.Equal("1", Change(log[^1], "moved")!.To);

        // On schedule there is no request and nobody who asked.
        factory.Directory.Unavailable = true;
        var scheduled = Assert.Single(await RecordedAsync(async () =>
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<DirectorySync>().RunAsync(DirectorySyncTrigger.Scheduled, null, false, default);
        }));
        Assert.Equal((AuditActor.System, AuditResult.Failed, "sync-failed", (string?)null),
            (scheduled.Actor, scheduled.Result, scheduled.Reason, scheduled.IpAddress));
    }

    // ---- The log itself ----

    [Fact]
    public async Task No_Secret_Reaches_The_Log()
    {
        const string wrongPassword = "Wrong-Password-Typed-9";
        var (admin, _) = await factory.CreateAdminAsync();
        var (_, token) = await factory.CreateTokenClientAsync(admin);
        (await admin.PutApiAsync("/api/admin/integrations/email", EmailForm)).EnsureSuccessStatusCode();
        (await admin.PutApiAsync("/api/admin/integrations/directory", DirectoryForm)).EnsureSuccessStatusCode();
        (await admin.PutApiAsync("/api/admin/integrations/keycloak", KeycloakForm)).EnsureSuccessStatusCode();
        await KeycloakLoginAsync($"kc-{Guid.NewGuid():N}@example.com", "taskel-user");
        await LoginAsync(factory.CreateClient(), wrongPassword, wrongPassword);
        await DirectoryLoginAsync(wrongPassword, wrongPassword);
        await ResetAsync();

        var everything = string.Join("\n", await factory.InDbAsync(db =>
            db.Database.SqlQueryRaw<string>("SELECT to_jsonb(a)::text AS \"Value\" FROM audit_log a").ToListAsync()));
        var stored = await factory.InDbAsync(async db =>
            (await db.Users.Where(u => u.PasswordHash != "").Select(u => u.PasswordHash).ToListAsync())
            .Concat(await db.ApiTokens.Select(t => t.TokenHash).ToListAsync()).ToList());

        Assert.Contains("smtp.saved.example", everything);
        Assert.All(
            [LocalPassword, DomainPassword, wrongPassword, token.Token, EmailForm.Password!, DirectoryForm.SyncPassword!,
                KeycloakForm.ClientSecret!, "configured-smtp-password", .. stored],
            secret => Assert.DoesNotContain(secret, everything, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Passwords_Written_Into_An_Address_Are_Not_Recorded()
    {
        var change = Assert.Single(SettingsDiff.Between(
            new KeycloakOptions { ClientSecret = "a" },
            new KeycloakOptions { ClientSecret = "b", Authority = "https://name:hidden@keycloak.test/realms/x" }));

        Assert.Equal(new AuditChange("authority", null, "https://***@keycloak.test/realms/x"), change);
    }

    [Fact]
    public async Task A_Change_And_Its_Entry_Are_Saved_Together_Or_Not_At_All()
    {
        var (_, user) = await factory.CreateUserAsync();
        ApiToken Token(string hash) => new() { UserId = user.Id, Name = "T", TokenHash = hash };
        var hash = Guid.NewGuid().ToString("N");

        var log = await RecordedAsync(() => factory.InDbAsync(async db =>
        {
            db.ApiTokens.Add(Token(hash));
            await db.SaveChangesAsync();

            // The same hash is refused by the database: neither the token nor its entry stays.
            var twin = db.ApiTokens.Add(Token(hash));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            // Saved after being corrected, it is recorded once.
            twin.Entity.TokenHash = Guid.NewGuid().ToString("N");
            return await db.SaveChangesAsync();
        }));
        Assert.Equal(2, log.Count);

        // And the other way round: when the entry cannot be written, neither is the change.
        await Assert.ThrowsAsync<DbUpdateException>(() => factory.InDbAsync(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == user.Id)).Department = "Never";
            db.AuditEntries.Add(new AuditEntry { Action = new string('x', 51) });
            return await db.SaveChangesAsync();
        }));
        Assert.Null(await factory.InDbAsync(db => db.Users.Where(u => u.Id == user.Id).Select(u => u.Department).SingleAsync()));
    }

    [Fact]
    public async Task Entries_Cannot_Be_Changed_Or_Deleted()
    {
        await factory.CreateUserAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => factory.InDbAsync(async db =>
        {
            (await db.AuditEntries.FirstAsync()).ActorName = "Someone else";
            return await db.SaveChangesAsync();
        }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => factory.InDbAsync(async db =>
        {
            db.AuditEntries.Remove(await db.AuditEntries.FirstAsync());
            return await db.SaveChangesAsync();
        }));
    }

    /// <summary>As the Linux guide sets it up: nginx adds the browser's address at the end of X-Forwarded-For.</summary>
    [Theory]
    [InlineData("true", "203.0.113.7", "203.0.113.7")]
    // What the browser itself claims comes first in the list, and is not believed.
    [InlineData("true", "10.9.9.9, 203.0.113.7", "203.0.113.7")]
    [InlineData("true", "2001:db8::5", "2001:db8::5")]
    [InlineData("true", "::ffff:203.0.113.7", "203.0.113.7")]
    // Without a proxy, the header is only something the browser says.
    [InlineData("false", "203.0.113.7", null)]
    public async Task The_Address_Is_The_Browsers_Also_Behind_A_Proxy(string enabled, string header, string? expected)
    {
        await using var proxied = factory.WithWebHostBuilder(b => b.UseSetting("FORWARDEDHEADERS_ENABLED", enabled));
        var client = proxied.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", header);

        var entry = Assert.Single(await RecordedAsync(() => LoginAsync(client, "nobody@example.com", "wrong")));

        Assert.Equal(expected, entry.IpAddress);
    }

    // ---- Forms ----

    private static readonly EmailSettingsRequest EmailForm = new(
        "smtp.saved.example", 2525, "taskel-sender", "saved-smtp-password", "tasks@saved.example", "Taskel Saved",
        RequireTls: true, NotificationsEnabled: true, PublicUrl: "https://taskel.test.invalid/");

    private static readonly DirectorySettingsRequest DirectoryForm = new(
        Enabled: true, Host: "dc.corp.example.com", Port: 636, Security: DirectorySecurity.Ldaps, Domain: "corp.example.com",
        BaseDn: "DC=corp,DC=example,DC=com", RequiredGroupDn: null, DepartmentAttribute: "department", ManagerGroupDn: null,
        AdminGroupDn: null, SyncGroups: true, GroupsBaseDn: null, TimeoutSeconds: 10,
        SyncEnabled: false, SyncUsername: "svc-taskel", SyncPassword: "Service-Pass-1");

    private static readonly KeycloakSettingsRequest KeycloakForm = new(
        Enabled: true, Authority: FakeKeycloak.Authority, ClientId: FakeKeycloak.ClientId, ClientSecret: FakeKeycloak.ClientSecret,
        DisplayName: "SSO", RequireHttpsMetadata: true, RequiredRole: null, AdminRole: null,
        ManagerRole: null, DepartmentClaim: "department", SyncGroups: false, GroupsClaim: "groups");

    private async Task KeycloakLoginAsync(string email, string role)
    {
        var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var start = await browser.GetAsync("/api/auth/keycloak/login");
        var query = System.Web.HttpUtility.ParseQueryString(start.Headers.Location!.Query);
        var code = factory.Keycloak.Authorize(query["nonce"]!,
            new() { ["sub"] = Guid.NewGuid().ToString(), ["email"] = email, ["email_verified"] = true, ["name"] = "Ioana Keycloak" },
            new() { ["realm_access"] = new Dictionary<string, object> { ["roles"] = new[] { role } } });
        var callback = await browser.GetAsync($"/api/auth/keycloak/callback?code={code}&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
    }
}
