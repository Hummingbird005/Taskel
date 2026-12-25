using System.Net;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>
/// Someone who moves to another department leaves everything behind: they stop seeing the tasks they had, their
/// open ones wait in the old department's De realocat list, and its manager gives them to someone else.
/// </summary>
[Collection(ApiCollection.Name)]
public class DepartmentMoveTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = Absences.Today();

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

    private static async Task CompleteAsync(HttpClient client, Guid taskId) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PostApiAsync($"/api/tasks/{taskId}/complete", new { })).StatusCode);

    private static async Task<List<ReassignEntry>> WaitingAsync(HttpClient manager, string query = "") =>
        (await manager.GetApiAsync<List<ReassignEntry>>($"/api/team/reassign{query}"))!;

    private static Task<HttpResponseMessage> ReassignAsync(HttpClient manager, Guid assigneeId, string? note, params Guid[] taskIds) =>
        manager.PostApiAsync("/api/team/reassign", new ReassignRequest(taskIds, assigneeId, note));

    private async Task<IReadOnlyList<EmailMessage>> EmailsAsync(string address, int count)
    {
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(address).Count < count; i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(address);
    }

    [Fact]
    public async Task Moving_Withdraws_Access_And_Leaves_The_Open_Tasks_To_The_Old_Manager()
    {
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var groupResponse = await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Echipa {Guid.NewGuid():N}"[..20], [anaUser.Id, danUser.Id]));
        var group = (await groupResponse.Content.ReadApiAsync<GroupDetail>())!;

        var own = await CreateTaskAsync(ana, "Raport lunar");
        var given = await CreateTaskAsync(manager, "Ofertă client", anaUser.Id);
        var asked = await CreateTaskAsync(ana, "Verifică factura", danUser.Id);
        var forGroup = await CreateTaskAsync(manager, "Pentru echipă", groupId: group.Id);
        var done = await CreateTaskAsync(ana, "Rezolvat deja");
        await CompleteAsync(ana, done.Id);

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, support);

        // Ana sees nothing of what she had: not her own, not what she asked of others, not the completed ones.
        Assert.Empty((await ana.GetApiAsync<List<TaskResponse>>("/api/tasks"))!);
        Assert.Empty((await ana.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!.Tasks);
        foreach (var id in new[] { own.Id, given.Id, asked.Id, forGroup.Id, done.Id })
            Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/tasks/{id}")).StatusCode);
        // She left the group made in Taskel; Dan keeps the task he was asked for and the group's.
        var groupNow = (await admin.GetApiAsync<GroupDetail>($"/api/admin/groups/{group.Id}"))!;
        Assert.DoesNotContain(groupNow.Members, m => m.Id == anaUser.Id);
        var dansTasks = (await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Contains(asked.Id, dansTasks);
        Assert.Contains(forGroup.Id, dansTasks);

        // The two she held wait for the Sales manager, who is told by email.
        var waiting = await WaitingAsync(manager);
        Assert.Equal(new[] { own.Id, given.Id }.Order(), waiting.Select(w => w.Task.Id).Order());
        Assert.All(waiting, w => Assert.Equal(anaUser.Id, w.From.Id));
        Assert.All(waiting, w => Assert.Equal(support, w.NowIn));
        // What she asked of Dan stays with him, and waits for a new creator to get the answer.
        var creators = (await manager.GetApiAsync<List<CreatorEntry>>("/api/team/reassign/creators"))!;
        Assert.Equal([asked.Id], creators.Select(c => c.Task.Id));
        Assert.Equal(3, (await manager.GetApiAsync<TeamResponse>($"/api/team?today={Today:yyyy-MM-dd}"))!.ToReassign);
        var mail = Assert.Single(await EmailsAsync(managerUser.Email, 1), m => m.Subject.StartsWith("De realocat"));
        Assert.Contains("2 task-uri deschise", mail.Body);
        Assert.Contains("Un task creat de el", mail.Body);
        Assert.Contains($"/?view=reassign", mail.Body);

        // Her workload in Support does not count them.
        var workload = (await manager.GetApiAsync<UserWorkloadResponse>(
            $"/api/users/{anaUser.Id}/workload?from={Today:yyyy-MM-dd}&to={Today.AddDays(30):yyyy-MM-dd}"))!;
        Assert.Equal(0, workload.Count);
    }

    [Fact]
    public async Task A_Task_Given_Back_To_Whoever_Created_It_Is_Simply_Theirs()
    {
        var sales = NewDepartment();
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (_, anaUser) = await CreateAsync(UserRole.User, sales);
        var task = await CreateTaskAsync(manager, "Ofertă client", anaUser.Id);
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, NewDepartment());

        (await ReassignAsync(manager, managerUser.Id, null, task.Id)).EnsureSuccessStatusCode();

        // With nobody else on it, it is in their own list, not among those they gave to others.
        var now = (await manager.GetApiAsync<TaskResponse>($"/api/tasks/{task.Id}"))!;
        Assert.Equal(TaskAccess.Creator, now.Access);
        Assert.Null(now.Assignee);
        Assert.Null(now.Group);
        Assert.Empty(await WaitingAsync(manager));
    }

    [Fact]
    public async Task The_Manager_Reassigns_Waiting_Tasks_Within_The_Department()
    {
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (otherManager, _) = await CreateAsync(UserRole.Manager, support);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (_, outsider) = await CreateAsync(UserRole.User, support);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);

        var first = await CreateTaskAsync(ana, "Raport lunar");
        var second = await CreateTaskAsync(manager, "Ofertă client", anaUser.Id);
        var third = await CreateTaskAsync(ana, "Inventar");
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, support);

        // Only the department's manager, only to someone in the department.
        Assert.Equal(HttpStatusCode.Forbidden, (await ReassignAsync(dan, danUser.Id, null, first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ReassignAsync(otherManager, outsider.Id, null, first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherManager.GetAsync($"/api/team/reassign?department={Uri.EscapeDataString(sales)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReassignAsync(manager, outsider.Id, null, first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReassignAsync(manager, anaUser.Id, null, first.Id)).StatusCode);

        // Two at once, with a message: Dan now holds them, sees them, and is told.
        var response = await ReassignAsync(manager, danUser.Id, "Clientul așteaptă până vineri.", first.Id, second.Id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reassigned = (await response.Content.ReadApiAsync<List<TaskResponse>>())!;
        // Her own task becomes Dan's entirely; the one she was given, Dan holds for the manager who asked.
        var mine = Assert.Single(reassigned, t => t.Id == first.Id);
        Assert.Equal(danUser.Id, mine.CreatedBy.Id);
        Assert.Null(mine.Assignee);
        Assert.Equal(danUser.Id, Assert.Single(reassigned, t => t.Id == second.Id).Assignee!.Id);
        // Both say they were Ana's until now.
        Assert.All(reassigned, t =>
        {
            Assert.Equal(anaUser.Id, t.TakenOver!.From.Id);
            Assert.Equal(TakeoverKind.Reassigned, t.TakenOver.How);
        });
        Assert.All((await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Where(t => t.Id == first.Id || t.Id == second.Id),
            t => Assert.Equal(anaUser.Id, t.TakenOver!.From.Id));
        Assert.Null(third.TakenOver);
        var dans = (await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Contains(first.Id, dans);
        Assert.Contains(second.Id, dans);
        var mails = await EmailsAsync(danUser.Email, 2);
        Assert.Contains(mails, m => m.Subject == $"Task realocat ție: {first.Title}" && m.Body.Contains("Clientul așteaptă"));

        // The history says who gave it, from whom, to whom.
        var messages = (await dan.GetApiAsync<List<TaskMessageResponse>>($"/api/tasks/{first.Id}/conversation"))!;
        var step = Assert.Single(messages, m => m.Kind == TaskMessageKind.Reassigned);
        Assert.Equal(managerUser.Id, step.Author!.Id);
        Assert.Contains("la " + danUser.DisplayName, step.Text);

        // Only the third still waits; a task already given cannot be given again from the list.
        Assert.Equal([third.Id], (await WaitingAsync(manager)).Select(w => w.Task.Id));
        Assert.Equal(HttpStatusCode.Conflict, (await ReassignAsync(manager, danUser.Id, null, first.Id)).StatusCode);

        // Dan completes one: it is Sales' work, in Sales' archive. Ana still does not see it.
        await CompleteAsync(dan, first.Id);
        Assert.Contains((await manager.GetApiAsync<TaskArchivePage>("/api/team/archive"))!.Tasks, t => t.Id == first.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/tasks/{first.Id}")).StatusCode);

        // An administrator may, on their own page, give a task to anyone, also back to Ana: then she sees it again.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostApiAsync("/api/admin/reassign", new ReassignRequest([third.Id], anaUser.Id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/tasks/{third.Id}")).StatusCode);
        Assert.Empty(await WaitingAsync(manager));
    }

    [Fact]
    public async Task A_First_Department_Or_The_Same_One_Is_Not_A_Move()
    {
        var sales = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, null);
        var task = await CreateTaskAsync(ana, "Fără departament încă");

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, sales);
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, sales.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/tasks/{task.Id}")).StatusCode);
        Assert.Empty(await WaitingAsync(manager));
        Assert.Contains((await manager.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!, t => t.Id == task.Id);
    }

    [Fact]
    public async Task Without_A_Manager_The_Administrators_Are_Told()
    {
        var (lonely, support) = (NewDepartment(), NewDepartment());
        var (ana, anaUser) = await CreateAsync(UserRole.User, lonely);
        var (_, adminUser) = await CreateAsync(UserRole.Admin, null);
        await CreateTaskAsync(ana, "Singurul task");

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, support);

        var mail = Assert.Single(await EmailsAsync(adminUser.Email, 1), m => m.Subject.StartsWith("De realocat"));
        Assert.Contains("Un task deschis", mail.Body);
        Assert.Contains("Administrare → De realocat", mail.Body);
    }
}
