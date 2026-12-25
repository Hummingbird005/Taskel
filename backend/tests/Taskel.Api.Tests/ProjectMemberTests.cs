using System.Net;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>People leaving a project: what they held waits to be reassigned; replaced, it goes to the new person.</summary>
[Collection(ApiCollection.Name)]
public class ProjectMemberTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? projectId, Guid? assigneeId = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: assigneeId, ProjectId: projectId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static SaveProjectRequest Request(string name, Guid[] members, Guid[] groups) =>
        new(name, null, null, null, null, [.. members], [.. groups]);

    private static async Task<ProjectDetail> ProjectAsync(HttpClient lead, Guid[] members, Guid[]? groups = null)
    {
        var response = await lead.PostApiAsync("/api/projects", Request($"Proiect {Guid.NewGuid():N}"[..24], members, groups ?? []));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    private static async Task<ProjectDetail> SaveAsync(HttpClient lead, ProjectDetail project, Guid[] members, Guid[] groups)
    {
        var response = await lead.PutApiAsync($"/api/projects/{project.Id}", Request(project.Name, members, groups));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    [Fact]
    public async Task Taken_Out_Of_A_Project_Someone_Leaves_Its_Open_Tasks_To_Their_Manager()
    {
        var sales = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(manager, [anaUser.Id, danUser.Id]);

        var given = await CreateTaskAsync(manager, "Ofertă", project.Id, anaUser.Id);
        var own = await CreateTaskAsync(ana, "Notițe", project.Id);
        var done = await CreateTaskAsync(manager, "Gata", project.Id, anaUser.Id);
        Assert.Equal(HttpStatusCode.OK, (await ana.PostApiAsync($"/api/tasks/{done.Id}/complete", new { })).StatusCode);
        var outside = await CreateTaskAsync(manager, "În afara proiectului", null, anaUser.Id);

        var saved = await SaveAsync(manager, project, [danUser.Id], []);
        Assert.Equal(2, saved.TasksMoved);

        // They wait in the department's list; Ana no longer has them, but keeps the rest.
        var waiting = (await manager.GetApiAsync<List<ReassignEntry>>("/api/team/reassign"))!.Select(e => e.Task.Id).ToList();
        Assert.Contains(given.Id, waiting);
        Assert.Contains(own.Id, waiting);
        Assert.DoesNotContain(done.Id, waiting);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/tasks/{given.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/tasks/{own.Id}")).StatusCode);
        var anasList = (await ana.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Contains(outside.Id, anasList);
        Assert.Contains(done.Id, anasList);

        // The manager gives them to someone in the project; the history says why.
        var reassigned = await manager.PostApiAsync("/api/team/reassign", new ReassignRequest([given.Id], danUser.Id, null));
        Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        var conversation = (await dan.GetApiAsync<List<TaskMessageResponse>>($"/api/tasks/{given.Id}/conversation"))!;
        Assert.Contains(conversation, m => m.Text?.Contains($"care a ieșit din proiectul {project.Name}") == true);
    }

    [Fact]
    public async Task Removing_A_Group_Takes_Its_Members_Out_With_Their_Tasks()
    {
        var sales = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var groupResponse = await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Grup {Guid.NewGuid():N}"[..20], [danUser.Id]));
        var group = (await groupResponse.Content.ReadApiAsync<GroupDetail>())!;
        var project = await ProjectAsync(manager, [], [group.Id]);
        var task = await CreateTaskAsync(manager, "Prezentare", project.Id, danUser.Id);

        Assert.Equal(1, (await SaveAsync(manager, project, [], [])).TasksMoved);
        Assert.Equal(HttpStatusCode.NotFound, (await dan.GetAsync($"/api/tasks/{task.Id}")).StatusCode);
        // Saving it again with the same people moves nothing.
        Assert.Equal(0, (await SaveAsync(manager, project, [], [])).TasksMoved);
    }

    [Fact]
    public async Task Replacing_A_Member_Gives_The_New_One_Everything_They_Held_And_Created_In_The_Project()
    {
        var sales = NewDepartment();
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (ion, ionUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(manager, [anaUser.Id, danUser.Id]);

        var given = await CreateTaskAsync(manager, "Ofertă", project.Id, anaUser.Id);
        var own = await CreateTaskAsync(ana, "Notițe", project.Id);
        var asked = await CreateTaskAsync(ana, "Verifică prețurile", project.Id, danUser.Id);
        var outside = await CreateTaskAsync(manager, "În afara proiectului", null, anaUser.Id);

        // Only whoever manages the project replaces people in it.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await dan.PostApiAsync($"/api/projects/{project.Id}/replace", new ReplaceMemberRequest(anaUser.Id, ionUser.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await manager.PostApiAsync($"/api/projects/{project.Id}/replace", new ReplaceMemberRequest(ionUser.Id, danUser.Id))).StatusCode);

        var response = await manager.PostApiAsync($"/api/projects/{project.Id}/replace",
            new ReplaceMemberRequest(anaUser.Id, ionUser.Id, "Ana trece pe alt proiect."));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = (await response.Content.ReadApiAsync<ProjectDetail>())!;
        Assert.Equal(3, detail.TasksMoved);
        Assert.Contains(detail.Members, m => m.Id == ionUser.Id);
        Assert.DoesNotContain(detail.Members, m => m.Id == anaUser.Id);

        var ionsTasks = (await ion.GetApiAsync<List<TaskResponse>>("/api/tasks"))!;
        var gotGiven = ionsTasks.Single(t => t.Id == given.Id);
        Assert.Equal(TaskAccess.Assignee, gotGiven.Access);
        Assert.Equal(managerUser.Id, gotGiven.CreatedBy.Id);
        var gotOwn = ionsTasks.Single(t => t.Id == own.Id);
        Assert.Equal(TaskAccess.Creator, gotOwn.Access);
        Assert.Null(gotOwn.Assignee);
        var gotAsked = ionsTasks.Single(t => t.Id == asked.Id);
        Assert.Equal(TaskAccess.Creator, gotAsked.Access);
        Assert.Equal(danUser.Id, gotAsked.Assignee!.Id);
        Assert.DoesNotContain(ionsTasks, t => t.Id == outside.Id);
        // Those Ana held are marked as taken over from her; the one Dan holds is not, only its creator changed.
        foreach (var held in new[] { gotGiven, gotOwn })
        {
            Assert.Equal(anaUser.Id, held.TakenOver!.From.Id);
            Assert.Equal(TakeoverKind.ProjectReplacement, held.TakenOver.How);
        }
        Assert.Null(gotAsked.TakenOver);
        // The mark stays once the task is done, and is in the project's report.
        Assert.Equal(HttpStatusCode.OK, (await ion.PostApiAsync($"/api/tasks/{given.Id}/complete", new { response = "Trimisă." })).StatusCode);
        var done = (await ion.GetApiAsync<TaskResponse>($"/api/tasks/{given.Id}"))!;
        Assert.Equal(anaUser.Id, done.TakenOver!.From.Id);
        var csv = await manager.GetStringAsync($"/api/projects/{project.Id}/export?format=csv");
        Assert.Contains("Preluat de la;Preluat pe", csv);
        var row = csv.Split('\n').Single(l => l.StartsWith("Ofertă;"));
        Assert.Contains($";{anaUser.DisplayName};{DateTime.UtcNow:dd.MM.yyyy}", row);

        // Ana keeps what is outside the project, and nothing of it.
        var anasList = (await ana.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Equal([outside.Id], anasList);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/tasks/{given.Id}")).StatusCode);

        // Each task's history has the step, and Ion was told.
        var conversation = (await ion.GetApiAsync<List<TaskMessageResponse>>($"/api/tasks/{given.Id}/conversation"))!;
        Assert.Contains(conversation, m => m.Text?.Contains("îl înlocuiește în proiectul") == true && m.Text.Contains("Ana trece pe alt proiect."));
        // Three about the tasks he received or now created, and one about joining the project.
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(ionUser.Email).Count < 4; i++) await Task.Delay(30);
        var emails = factory.Emails.NotificationsTo(ionUser.Email);
        Assert.Equal(4, emails.Count);
        Assert.Single(emails, m => m.Subject.StartsWith("Faci parte din proiectul") || m.Subject.StartsWith("Ești responsabilul"));
    }
}
