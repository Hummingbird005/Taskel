using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Data;
using Taskel.Api.Directory;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>The API on a database of its own: the sync looks at every directory account in it.</summary>
public class DirectorySyncApiFactory : TaskelApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_sync");

    public async Task<T> InDbAsync<T>(Func<TaskelDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TaskelDbContext>());
    }
}

[CollectionDefinition(Name)]
public class DirectorySyncCollection : ICollectionFixture<DirectorySyncApiFactory>
{
    public const string Name = "DirectorySync";
}

/// <summary>
/// The periodic Active Directory sync: Taskel's directory accounts follow the directory without waiting for a sign-in.
/// Moves and departures go through the same steps as by hand, and a safety limit stops a run that would change too much.
/// </summary>
[Collection(DirectorySyncCollection.Name)]
public class DirectorySyncTests(DirectorySyncApiFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private const string Password = "Domain-Pass-1";

    private static DirectorySettingsRequest Form(int percent = 100, bool scheduled = false, string? password = "Service-Pass-1") => new(
        Enabled: true, Host: "dc.corp.example.com", Port: 636, Security: DirectorySecurity.Ldaps, Domain: "corp.example.com",
        BaseDn: "DC=corp,DC=example,DC=com", RequiredGroupDn: null, DepartmentAttribute: "department", ManagerGroupDn: null,
        AdminGroupDn: null, SyncGroups: true, GroupsBaseDn: null, TimeoutSeconds: 10,
        SyncEnabled: scheduled, SyncUsername: "svc-taskel", SyncPassword: password, SyncIntervalHours: 6, SyncMaxChangesPercent: percent);

    private async Task<HttpClient> AdminAsync(int percent = 100)
    {
        var (client, user) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(user.Id, UserRole.Admin, null);
        (await client.PutApiAsync("/api/admin/integrations/directory", Form(percent))).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<DirectorySyncRunResponse> SyncAsync(HttpClient admin, bool force = false)
    {
        var response = await admin.PostApiAsync("/api/admin/integrations/directory/sync", new DirectorySyncRequest(force));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadApiAsync<DirectorySyncRunResponse>())!;
    }

    /// <summary>A directory account that has signed in once, with its client.</summary>
    private async Task<(HttpClient Client, UserResponse User, string Username)> DirectoryUserAsync(string? department, params string[] groups)
    {
        var username = $"u{Guid.NewGuid():N}"[..16];
        factory.Directory.AddAccount(username, Password, displayName: "Ana " + username, department: department, groups: groups);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login/directory", new DirectoryLoginRequest(username, Password));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (client, (await login.Content.ReadApiAsync<UserResponse>())!, username);
    }

    private Task<Taskel.Api.Models.User> UserAsync(Guid id) =>
        factory.InDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

    private static string NewDepartment() => $"Dep {Guid.NewGuid():N}"[..16];

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, null, TaskPriority.Medium));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private Task<HttpResponseMessage> SignInAsync(string username) =>
        factory.CreateClient().PostAsJsonAsync("/api/auth/login/directory", new DirectoryLoginRequest(username, Password));

    [Fact]
    public async Task A_Run_Brings_Name_Department_And_Groups_In_Step_Without_A_Sign_In()
    {
        var admin = await AdminAsync();
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (manager, managerUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(managerUser.Id, UserRole.Manager, sales);
        var (ana, anaUser, username) = await DirectoryUserAsync(sales, "Vanzari EU");
        var task = await CreateTaskAsync(ana, "Ofertă");

        var account = factory.Directory.AddAccount(username, Password); // a fresh id would be another person: keep it
        var before = await UserAsync(anaUser.Id);
        factory.Directory.Replace(username, Password, account with
        {
            DirectoryId = before.DirectoryId!, Email = before.Email, DisplayName = "Ana Pop", Department = support,
            Groups = [new DirectoryGroup("CN=Suport,OU=Groups,DC=corp,DC=example,DC=com", "Suport")]
        });

        var run = await SyncAsync(admin);
        Assert.Equal(DirectorySyncOutcome.Succeeded, run.Outcome);
        Assert.True(run.Moved >= 1);

        var after = await UserAsync(anaUser.Id);
        Assert.Equal("Ana Pop", after.DisplayName);
        Assert.Equal(support, after.Department);
        var groups = await factory.InDbAsync(db => db.GroupMembers.Where(m => m.UserId == anaUser.Id)
            .Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => g.Name).ToListAsync());
        Assert.Equal(["Suport"], groups);
        // The move went through the usual steps: the task waits for the old department's manager.
        var waiting = (await manager.GetApiAsync<List<ReassignEntry>>("/api/team/reassign"))!;
        Assert.Contains(waiting, w => w.Task.Id == task.Id);

        // Nothing changed since: the next run finds nothing to do for her.
        var again = await SyncAsync(admin);
        Assert.Equal(0, again.Moved);
        Assert.DoesNotContain(again.Changes, c => c.UserId == anaUser.Id);
    }

    [Fact]
    public async Task Accounts_Gone_From_The_Directory_Leave_And_Come_Back_When_It_Lets_Them_In()
    {
        var admin = await AdminAsync();
        var sales = NewDepartment();
        var (manager, managerUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(managerUser.Id, UserRole.Manager, sales);
        var (removedClient, removed, removedName) = await DirectoryUserAsync(sales);
        var (_, disabled, disabledName) = await DirectoryUserAsync(sales);
        var (_, outOfGroup, outOfGroupName) = await DirectoryUserAsync(sales);
        var (_, byHand, _) = await DirectoryUserAsync(sales);
        var task = await CreateTaskAsync(removedClient, "Raport");
        (await admin.PostAsync($"/api/admin/users/{byHand.Id}/leave", null)).EnsureSuccessStatusCode();

        factory.Directory.Remove(removedName);
        factory.Directory.SetState(disabledName, DirectoryAccountState.Disabled);
        factory.Directory.SetState(outOfGroupName, DirectoryAccountState.NotInRequiredGroup);
        var run = await SyncAsync(admin);

        Assert.Equal(DirectorySyncOutcome.Succeeded, run.Outcome);
        Assert.Equal(3, run.Left);
        foreach (var id in new[] { removed.Id, disabled.Id, outOfGroup.Id })
        {
            var user = await UserAsync(id);
            Assert.NotNull(user.LeftAt);
            Assert.True(user.LeftByDirectory);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await removedClient.GetAsync("/api/tasks")).StatusCode);
        Assert.Contains((await manager.GetApiAsync<List<ReassignEntry>>("/api/team/reassign"))!, w => w.Task.Id == task.Id);
        Assert.Contains(factory.Emails.NotificationsTo(managerUser.Email), m => m.Subject.StartsWith("De realocat"));

        // Back in the directory: the sync brings back those it deactivated, not the one marked by hand.
        factory.Directory.Restore(removedName);
        factory.Directory.Restore(disabledName);
        var back = await SyncAsync(admin);
        Assert.Equal(2, back.Reactivated);
        Assert.Null((await UserAsync(removed.Id)).LeftAt);
        Assert.Null((await UserAsync(disabled.Id)).LeftAt);
        Assert.NotNull((await UserAsync(byHand.Id)).LeftAt);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(removedName)).StatusCode);

        // A sign-in brings them back too, before the next run.
        factory.Directory.Restore(outOfGroupName);
        Assert.Equal(HttpStatusCode.OK, (await SignInAsync(outOfGroupName)).StatusCode);
        Assert.Null((await UserAsync(outOfGroup.Id)).LeftAt);
    }

    [Fact]
    public async Task Too_Many_Changes_Stop_The_Run_Until_An_Administrator_Applies_Them()
    {
        var admin = await AdminAsync(percent: 1);
        var people = new List<(UserResponse User, string Username)>();
        for (var i = 0; i < DirectoryOptions.SyncMinimumLimit + 1; i++)
        {
            var (_, user, username) = await DirectoryUserAsync(NewDepartment());
            people.Add((user, username));
        }
        foreach (var (_, username) in people) factory.Directory.Remove(username);

        var blocked = await SyncAsync(admin);
        Assert.Equal(DirectorySyncOutcome.Blocked, blocked.Outcome);
        Assert.Contains("safety limit", blocked.Message);
        Assert.All(people, p => Assert.Contains(blocked.Changes, c => c.UserId == p.User.Id && c.Reason == "missing"));
        foreach (var (user, _) in people) Assert.Null((await UserAsync(user.Id)).LeftAt);

        var forced = await SyncAsync(admin, force: true);
        Assert.Equal(DirectorySyncOutcome.Succeeded, forced.Outcome);
        foreach (var (user, _) in people) Assert.NotNull((await UserAsync(user.Id)).LeftAt);
    }

    [Fact]
    public async Task An_Unreachable_Or_Empty_Directory_Changes_Nothing()
    {
        var admin = await AdminAsync();
        var (_, ana, _) = await DirectoryUserAsync(NewDepartment());

        factory.Directory.Unavailable = true;
        try
        {
            var failed = await SyncAsync(admin);
            Assert.Equal(DirectorySyncOutcome.Failed, failed.Outcome);
        }
        finally
        {
            factory.Directory.Unavailable = false;
        }

        factory.Directory.Empty = true;
        try
        {
            var empty = await SyncAsync(admin);
            Assert.Equal(DirectorySyncOutcome.Failed, empty.Outcome);
            Assert.Contains("no accounts", empty.Message);
        }
        finally
        {
            factory.Directory.Empty = false;
        }
        Assert.Null((await UserAsync(ana.Id)).LeftAt);
    }

    [Fact]
    public async Task The_Service_Account_Password_Stays_Secret_And_Only_Administrators_Run_The_Sync()
    {
        var admin = await AdminAsync();
        var saved = (await admin.GetApiAsync<DirectorySettingsResponse>("/api/admin/integrations/directory"))!;
        Assert.Equal("svc-taskel", saved.SyncUsername);
        Assert.True(saved.Status.SecretSaved);
        Assert.DoesNotContain("Service-Pass-1", await admin.GetStringAsync("/api/admin/integrations/directory"));

        // Saving again without a password keeps it; the sync reads the directory with it.
        (await admin.PutApiAsync("/api/admin/integrations/directory", Form(scheduled: true, password: null))).EnsureSuccessStatusCode();
        await SyncAsync(admin);
        Assert.Equal("Service-Pass-1", factory.Directory.LastSyncedWith!.SyncPassword);
        Assert.Equal("svc-taskel", factory.Directory.LastSyncedWith.SyncUsername);

        var status = (await admin.GetApiAsync<DirectorySyncStatusResponse>("/api/admin/integrations/directory/sync"))!;
        Assert.True(status.Ready);
        Assert.True(status.Scheduled);
        Assert.NotNull(status.NextRunAt);
        Assert.True(status.NextRunAt > DateTime.UtcNow.AddHours(5));
        Assert.Equal(DirectorySyncTrigger.Manual, status.Runs[0].Trigger);

        var (user, _) = await factory.CreateUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostApiAsync("/api/admin/integrations/directory/sync", new DirectorySyncRequest())).StatusCode);

        // Without a service account a run cannot start.
        (await admin.PutApiAsync("/api/admin/integrations/directory", Form(password: ""))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostApiAsync("/api/admin/integrations/directory/sync", new DirectorySyncRequest())).StatusCode);
        (await admin.PutApiAsync("/api/admin/integrations/directory", Form())).EnsureSuccessStatusCode();
    }

    [Fact]
    public void The_Limit_Is_A_Share_Of_The_Accounts_With_A_Floor()
    {
        Assert.Equal(DirectoryOptions.SyncMinimumLimit, DirectorySync.Limit(10, 10));
        Assert.Equal(100, DirectorySync.Limit(1000, 10));
        Assert.Equal(11, DirectorySync.Limit(101, 10));
        var options = new DirectoryOptions { SyncIntervalHours = 6 };
        var last = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Utc);
        Assert.Equal(last.AddHours(6), DirectorySyncScheduler.NextRun(last, options, last));
    }
}
