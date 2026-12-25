using System.Net;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>
/// What someone who moved or left had given to others: the answers need a new creator, chosen by the manager; and a
/// task they had taken from a group can go back to it.
/// </summary>
[Collection(ApiCollection.Name)]
public class ReassignCreatorTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? assigneeId = null, Guid? groupId = null)
    {
        var response = await client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, null, TaskPriority.Medium, AssigneeId: assigneeId, GroupId: groupId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task<List<CreatorEntry>> CreatorsAsync(HttpClient manager, string query = "") =>
        (await manager.GetApiAsync<List<CreatorEntry>>($"/api/team/reassign/creators{query}"))!;

    private static Task<HttpResponseMessage> ChooseAsync(HttpClient manager, Guid creatorId, params Guid[] taskIds) =>
        manager.PostApiAsync("/api/team/reassign/creator", new CreatorRequest(taskIds, creatorId, "Tu primești răspunsul."));

    private async Task<IReadOnlyList<EmailMessage>> EmailsAsync(string address, Func<EmailMessage, bool> which)
    {
        for (var i = 0; i < 100 && !factory.Emails.NotificationsTo(address).Any(which); i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(address);
    }

    private async Task<Guid> GroupAsync(HttpClient admin, params Guid[] members)
    {
        var response = await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Grup {Guid.NewGuid():N}"[..20], [.. members]));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadApiAsync<GroupDetail>())!.Id;
    }

    [Fact]
    public async Task What_Someone_Who_Left_Gave_To_Others_Gets_A_New_Creator_Who_Receives_The_Answer()
    {
        var sales = NewDepartment();
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (_, elena) = await CreateAsync(UserRole.User, sales);
        var (otherManager, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (_, outsider) = await CreateAsync(UserRole.User, NewDepartment());
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var asked = await CreateTaskAsync(ana, "Verifică factura", danUser.Id);

        (await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null)).EnsureSuccessStatusCode();

        // It stays with Dan, who keeps working on it, and waits for a new creator in Sales' list.
        Assert.Contains((await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!, t => t.Id == asked.Id);
        var entry = Assert.Single(await CreatorsAsync(manager));
        Assert.Equal(asked.Id, entry.Task.Id);
        Assert.Equal(anaUser.Id, entry.From.Id);
        Assert.True(entry.From.HasLeft);
        Assert.Equal(danUser.Id, entry.Task.Assignee!.Id);

        // Only Sales' manager, only someone in Sales.
        Assert.Equal(HttpStatusCode.Forbidden, (await ChooseAsync(otherManager, outsider.Id, asked.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await dan.GetAsync("/api/team/reassign/creators")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ChooseAsync(manager, outsider.Id, asked.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ChooseAsync(manager, anaUser.Id, asked.Id)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await ChooseAsync(manager, elena.Id, asked.Id)).StatusCode);
        Assert.Empty(await CreatorsAsync(manager));
        Assert.Contains(await EmailsAsync(elena.Email, m => m.Subject.StartsWith("Ești creatorul")),
            m => m.Subject == $"Ești creatorul task-ului: {asked.Title}" && m.Body.Contains("Tu primești răspunsul."));
        var task = (await dan.GetApiAsync<TaskResponse>($"/api/tasks/{asked.Id}"))!;
        Assert.Equal(elena.Id, task.CreatedBy.Id);
        var step = Assert.Single((await dan.GetApiAsync<List<TaskMessageResponse>>($"/api/tasks/{asked.Id}/conversation"))!,
            m => m.Kind == TaskMessageKind.CreatorChanged);
        Assert.Contains("a plecat din organizație", step.Text);
        Assert.Equal(managerUser.Id, step.Author!.Id);
        Assert.Equal(HttpStatusCode.Conflict, (await ChooseAsync(manager, elena.Id, asked.Id)).StatusCode);
    }

    [Fact]
    public async Task Distributed_Copies_Follow_The_Task_They_Came_From()
    {
        var sales = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (andrei, andreiUser) = await CreateAsync(UserRole.User, sales);
        var (_, elenaUser) = await CreateAsync(UserRole.User, sales);
        var (ion, ionUser) = await CreateAsync(UserRole.User, sales);
        var task = await CreateTaskAsync(ana, "Prețuri 2027");
        var distributed = await ana.PostApiAsync($"/api/tasks/{task.Id}/distribute",
            new { recipients = new[] { andreiUser.Id.ToString(), elenaUser.Id.ToString() }, message = "Prețurile voastre." });
        var parent = (await distributed.Content.ReadApiAsync<TaskResponse>())!;
        var copyId = parent.Distributions!.Single(d => d.Assignee?.Id == andreiUser.Id).TaskId;

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, NewDepartment());
        Assert.Equal(2, (await CreatorsAsync(manager)).Count);

        // The task she distributed goes to Ion: he becomes its creator, and so of the copies, which leave the list.
        var response = await manager.PostApiAsync("/api/team/reassign", new ReassignRequest([task.Id], ionUser.Id, null));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var given = Assert.Single((await response.Content.ReadApiAsync<List<TaskResponse>>())!);
        Assert.Equal(ionUser.Id, given.CreatedBy.Id);
        Assert.Equal(TaskState.Waiting, given.State);
        Assert.Empty(await CreatorsAsync(manager));

        // Andrei's answer reaches Ion.
        Assert.Equal(HttpStatusCode.OK, (await andrei.PostApiAsync($"/api/tasks/{copyId}/complete", new { response = "Lista e gata." })).StatusCode);
        Assert.Contains(await EmailsAsync(ionUser.Email, m => m.Body.Contains("Lista e gata.")), m => m.Body.Contains("Lista e gata."));
        Assert.Contains((await ion.GetApiAsync<List<TaskResponse>>("/api/tasks"))!, t => t.Id == task.Id);
    }

    [Fact]
    public async Task A_Task_Taken_From_A_Group_Can_Go_Back_To_It()
    {
        var sales = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var group = await GroupAsync(admin, anaUser.Id, danUser.Id);
        var fromManager = await CreateTaskAsync(manager, "Pentru echipă", groupId: group);
        var fromAna = await CreateTaskAsync(ana, "Tot pentru echipă", groupId: group);
        var plain = await CreateTaskAsync(ana, "Doar al ei");
        Assert.Equal(HttpStatusCode.OK, (await ana.PostAsync($"/api/tasks/{fromManager.Id}/claim", null)).StatusCode);

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, NewDepartment());

        // Back to the group needs every task to have one; and a person or the group, not both.
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostApiAsync("/api/team/reassign",
            new ReassignRequest([fromManager.Id, plain.Id], null, null, ToGroup: true))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostApiAsync("/api/team/reassign",
            new ReassignRequest([fromManager.Id], danUser.Id, null, ToGroup: true))).StatusCode);

        var response = await manager.PostApiAsync("/api/team/reassign",
            new ReassignRequest([fromManager.Id], null, "Cine are timp.", ToGroup: true));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var back = Assert.Single((await response.Content.ReadApiAsync<List<TaskResponse>>())!);
        Assert.Null(back.Assignee);
        Assert.Equal(group, back.Group!.Id);
        // Dan can take them again; he is told.
        Assert.Equal(HttpStatusCode.OK, (await dan.PostAsync($"/api/tasks/{fromManager.Id}/claim", null)).StatusCode);
        Assert.Contains(await EmailsAsync(danUser.Email, m => m.Subject.StartsWith("Task înapoi în grupul")),
            m => m.Subject == $"Task înapoi în grupul {fromManager.Group!.Name}: {fromManager.Title}");

        // The one Ana created for the group, nobody had taken: it stays there, and waits for a new creator.
        Assert.Equal([fromAna.Id], (await CreatorsAsync(manager)).Select(c => c.Task.Id));
    }
}
