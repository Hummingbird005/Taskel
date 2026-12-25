using System.Net;
using System.Net.Http.Json;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>
/// Someone who leaves the organization is shut out at once, everywhere, and leaves everything behind, like a move:
/// their open tasks wait for their department's manager. An administrator can bring them back.
/// </summary>
[Collection(ApiCollection.Name)]
public class LeavingTests(TaskelApiFactory factory)
{
    private const string Password = "test-password-123";
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = Absences.Today();

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? assigneeId = null, DateOnly? due = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, due, TaskPriority.Medium, AssigneeId: assigneeId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private Task<HttpResponseMessage> LoginAsync(string email) =>
        factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));

    private async Task<IReadOnlyList<EmailMessage>> EmailsAsync(string address, int count)
    {
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(address).Count < count; i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(address);
    }

    [Fact]
    public async Task Leaving_Shuts_The_Person_Out_And_Leaves_Their_Tasks_To_The_Manager()
    {
        var sales = NewDepartment();
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var (tokenClient, _) = await factory.CreateTokenClientAsync(ana);
        var own = await CreateTaskAsync(ana, "Raport lunar");
        var asked = await CreateTaskAsync(manager, "Ofertă client", anaUser.Id);

        // Only administrators, and not on themselves.
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null)).StatusCode);
        var adminId = (await admin.GetApiAsync<UserResponse>("/api/auth/me"))!.Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/admin/users/{adminId}/leave", null)).StatusCode);

        var left = await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null);
        Assert.Equal(HttpStatusCode.OK, left.StatusCode);
        Assert.NotNull((await left.Content.ReadApiAsync<AdminUserResponse>())!.LeftAt);

        // Out everywhere: the open session, the API token, a new sign-in.
        Assert.Equal(HttpStatusCode.Unauthorized, (await ana.GetAsync("/api/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tokenClient.GetAsync("/api/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(anaUser.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest(anaUser.Email, "wrong-password"))).StatusCode);

        // Not offered to anyone, not in the team, shown as having left.
        var found = (await manager.GetApiAsync<List<UserSummary>>($"/api/users?search={Uri.EscapeDataString(anaUser.Email)}"))!;
        Assert.Empty(found);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostApiAsync("/api/tasks",
            new CreateTaskRequest("Încă unul", null, null, TaskPriority.Medium, AssigneeId: anaUser.Id))).StatusCode);
        var team = (await manager.GetApiAsync<TeamResponse>($"/api/team?today={Today:yyyy-MM-dd}"))!;
        Assert.DoesNotContain(team.Members, m => m.User.Id == anaUser.Id);
        Assert.Equal(2, team.ToReassign);

        var waiting = (await manager.GetApiAsync<List<ReassignEntry>>("/api/team/reassign"))!;
        Assert.Equal(new[] { own.Id, asked.Id }.Order(), waiting.Select(w => w.Task.Id).Order());
        Assert.All(waiting, w => Assert.True(w.From.HasLeft));
        Assert.All(waiting, w => Assert.EndsWith("(plecat)", w.From.DisplayName));
        Assert.All(waiting, w => Assert.Null(w.NowIn));

        var mail = Assert.Single(await EmailsAsync(managerUser.Email, 1), m => m.Subject.StartsWith("De realocat"));
        Assert.Contains("a plecat din organizație", mail.Body);
    }

    [Fact]
    public async Task A_Person_Brought_Back_Signs_In_Again_With_A_Fresh_Start()
    {
        var sales = NewDepartment();
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var before = await CreateTaskAsync(ana, "Dinainte de plecare");

        await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null);
        var back = await admin.PostAsync($"/api/admin/users/{anaUser.Id}/reactivate", null);
        Assert.Null((await back.Content.ReadApiAsync<AdminUserResponse>())!.LeftAt);

        var login = await LoginAsync(anaUser.Email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var again = factory.CreateClient();
        await again.PostAsJsonAsync("/api/auth/login", new LoginRequest(anaUser.Email, Password));
        Assert.Equal(HttpStatusCode.NotFound, (await again.GetAsync($"/api/tasks/{before.Id}")).StatusCode);
        var fresh = await CreateTaskAsync(again, "După revenire");
        Assert.Equal([fresh.Id], (await again.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id));
    }

    [Fact]
    public async Task Tasks_Of_Someone_Without_A_Department_Go_To_The_Administrators()
    {
        var (ana, anaUser) = await CreateAsync(UserRole.User, null);
        var (admin, adminUser) = await CreateAsync(UserRole.Admin, null);
        var (manager, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (_, dan) = await CreateAsync(UserRole.User, NewDepartment());
        var task = await CreateTaskAsync(ana, "Fără departament");

        await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null);

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/admin/reassign")).StatusCode);
        var unplaced = Assert.Single((await admin.GetApiAsync<List<WaitingDepartment>>("/api/admin/reassign/departments"))!, d => d.Department is null);
        Assert.True(unplaced is { Count: >= 1, HasManager: false });
        var waiting = (await admin.GetApiAsync<List<ReassignEntry>>("/api/admin/reassign"))!;
        Assert.Contains(waiting, w => w.Task.Id == task.Id);
        var mail = Assert.Single(await EmailsAsync(adminUser.Email, 1), m => m.Body.Contains(anaUser.DisplayName!) && m.Subject.StartsWith("De realocat"));
        Assert.Contains("Administrare → De realocat", mail.Body);
        Assert.Contains("/admin.html#realocat", mail.Body);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostApiAsync("/api/admin/reassign", new ReassignRequest([task.Id], dan.Id, null))).StatusCode);
        Assert.DoesNotContain((await admin.GetApiAsync<List<ReassignEntry>>("/api/admin/reassign"))!, w => w.Task.Id == task.Id);
    }

    [Fact]
    public async Task Waiting_Tasks_With_A_Due_Date_Do_Not_Count_In_The_Workload_Of_Whoever_Moved()
    {
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (_, anaUser) = await CreateAsync(UserRole.User, sales);
        await CreateTaskAsync(manager, "Cu termen", anaUser.Id, Today.AddDays(2));
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, support);

        var workload = (await manager.GetApiAsync<UserWorkloadResponse>(
            $"/api/users/{anaUser.Id}/workload?from={Today:yyyy-MM-dd}&to={Today.AddDays(30):yyyy-MM-dd}"))!;
        Assert.Equal(0, workload.Count);
    }
}
