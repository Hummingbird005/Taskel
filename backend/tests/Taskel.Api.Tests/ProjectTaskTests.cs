using System.Net;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>Tasks in projects: they go only to the project's people and groups, and all of them may read them.</summary>
[Collection(ApiCollection.Name)]
public class ProjectTaskTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static string NewName() => $"Proiect {Guid.NewGuid():N}"[..24];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static Task<HttpResponseMessage> PostTaskAsync(HttpClient client, string title, Guid? projectId,
        Guid? assigneeId = null, Guid? groupId = null) =>
        client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: assigneeId, GroupId: groupId, ProjectId: projectId));

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? projectId,
        Guid? assigneeId = null, Guid? groupId = null)
    {
        var response = await PostTaskAsync(client, title, projectId, assigneeId, groupId);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private async Task<GroupDetail> GroupAsync(HttpClient admin, params Guid[] members)
    {
        var response = await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Grup {Guid.NewGuid():N}"[..20], [.. members]));
        return (await response.Content.ReadApiAsync<GroupDetail>())!;
    }

    private static async Task<ProjectDetail> ProjectAsync(HttpClient lead, Guid[] members, Guid[] groups)
    {
        var response = await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest(NewName(), null, null, null, null, [.. members], [.. groups]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    [Fact]
    public async Task Project_Tasks_Go_Only_To_The_Projects_People_And_Groups()
    {
        var sales = NewDepartment();
        var (lead, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (_, danUser) = await CreateAsync(UserRole.User, NewDepartment());
        var (outsider, outsiderUser) = await CreateAsync(UserRole.User, sales);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var group = await GroupAsync(admin, danUser.Id);
        var otherGroup = await GroupAsync(admin, outsiderUser.Id);
        var project = await ProjectAsync(lead, [anaUser.Id], [group.Id]);

        var forAna = await CreateTaskAsync(lead, "Pregătește oferta", project.Id, anaUser.Id);
        Assert.Equal(project.Id, forAna.Project!.Id);
        Assert.Equal(project.Name, forAna.Project.Name);
        await CreateTaskAsync(lead, "Pentru grup", project.Id, groupId: group.Id);
        await CreateTaskAsync(lead, "Pentru Dan", project.Id, danUser.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostTaskAsync(lead, "Cuiva din afară", project.Id, outsiderUser.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostTaskAsync(lead, "Alt grup", project.Id, groupId: otherGroup.Id)).StatusCode);
        // Someone outside the project cannot put tasks in it, not even for themselves.
        Assert.Equal(HttpStatusCode.BadRequest, (await PostTaskAsync(outsider, "Al meu", project.Id)).StatusCode);

        // Passing it on, reassigning it and distributing it stay within the project.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ana.PostApiAsync($"/api/tasks/{forAna.Id}/forward", new ForwardTaskRequest(outsiderUser.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await lead.PutApiAsync($"/api/tasks/{forAna.Id}/assignee", new AssignTaskRequest(outsiderUser.Id))).StatusCode);
        var forwarded = await ana.PostApiAsync($"/api/tasks/{forAna.Id}/forward", new ForwardTaskRequest(GroupId: group.Id));
        Assert.Equal(HttpStatusCode.OK, forwarded.StatusCode);

        var own = await CreateTaskAsync(lead, "Plan general", project.Id);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await lead.PostApiAsync($"/api/tasks/{own.Id}/distribute", new DistributeTaskRequest([outsiderUser.Id.ToString()]))).StatusCode);
        var distributed = await lead.PostApiAsync($"/api/tasks/{own.Id}/distribute",
            new DistributeTaskRequest([anaUser.Id.ToString(), $"group:{group.Id}"]));
        Assert.Equal(HttpStatusCode.OK, distributed.StatusCode);
        var copies = (await distributed.Content.ReadApiAsync<TaskResponse>())!.Distributions!;
        Assert.Equal(2, copies.Count);
        var anasTasks = (await ana.GetApiAsync<List<TaskResponse>>("/api/tasks"))!;
        Assert.Equal(project.Id, anasTasks.Single(t => t.DistributedFrom?.Id == own.Id).Project!.Id);

        // From an email too.
        var email = new CreateTaskFromEmailRequest("Cerere client", Recipients: [outsiderUser.Id.ToString()], ProjectId: project.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/tasks/from-email/distribute", email)).StatusCode);
        var fromEmail = await lead.PostApiAsync("/api/tasks/from-email/distribute", email with { Recipients = [anaUser.Id.ToString()] });
        Assert.Equal(HttpStatusCode.Created, fromEmail.StatusCode);
        var emailTask = (await fromEmail.Content.ReadApiAsync<DistributedEmailResponse>())!.TaskIds.Single();
        Assert.Equal(project.Id, (await ana.GetApiAsync<TaskResponse>($"/api/tasks/{emailTask}"))!.Project!.Id);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await outsider.PostApiAsync("/api/tasks/from-email", new CreateTaskFromEmailRequest("Al meu", ProjectId: project.Id))).StatusCode);

        // A closed project takes no new tasks; those in it stay.
        Assert.Equal(HttpStatusCode.OK, (await lead.PostApiAsync($"/api/projects/{project.Id}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostTaskAsync(lead, "Prea târziu", project.Id, anaUser.Id)).StatusCode);
        Assert.Equal(project.Id, (await ana.GetApiAsync<TaskResponse>($"/api/tasks/{own.Id}"))!.Project!.Id);
    }

    [Fact]
    public async Task Members_Read_Every_Project_Task_Which_Stays_Out_Of_Their_Own_Lists()
    {
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (lead, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, support);
        var (outsider, _) = await CreateAsync(UserRole.User, sales);
        var (supportManager, _) = await CreateAsync(UserRole.Manager, support);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var group = await GroupAsync(admin, danUser.Id);
        var project = await ProjectAsync(lead, [anaUser.Id], [group.Id]);

        var forAna = await CreateTaskAsync(lead, "Pregătește oferta", project.Id, anaUser.Id);
        var forDan = await CreateTaskAsync(lead, "Verifică prețurile", project.Id, danUser.Id);
        var outside = await CreateTaskAsync(lead, "În afara proiectului", null, anaUser.Id);

        // Dan, in the project through its group, reads Ana's task but cannot change it.
        var read = (await dan.GetApiAsync<TaskResponse>($"/api/tasks/{forAna.Id}"))!;
        Assert.Equal(TaskAccess.Viewer, read.Access);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await dan.PutApiAsync($"/api/tasks/{forAna.Id}", new UpdateTaskRequest("Altceva", null, false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dan.GetAsync($"/api/tasks/{outside.Id}")).StatusCode);
        // His own lists hold only his own work.
        var dansList = (await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Equal([forDan.Id], dansList);
        // The project shows them all.
        var projectTasks = (await dan.GetApiAsync<List<TaskResponse>>($"/api/projects/{project.Id}/tasks"))!;
        Assert.Equal(new[] { forAna.Id, forDan.Id }.Order(), projectTasks.Select(t => t.Id).Order());
        Assert.Equal(TaskAccess.Assignee, projectTasks.Single(t => t.Id == forDan.Id).Access);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{project.Id}/tasks")).StatusCode);

        // Others do not see it; a manager who sees the project through their people gets their department's tasks.
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/tasks/{forAna.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}/tasks")).StatusCode);
        Assert.Equal([forDan.Id],
            (await supportManager.GetApiAsync<List<TaskResponse>>($"/api/projects/{project.Id}/tasks"))!.Select(t => t.Id));

        // Leaving the group takes Dan out of the project, and its tasks with it.
        await admin.PutApiAsync($"/api/admin/groups/{group.Id}", new SaveGroupRequest(group.Name, []));
        Assert.Equal(HttpStatusCode.NotFound, (await dan.GetAsync($"/api/tasks/{forAna.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dan.GetAsync($"/api/projects/{project.Id}/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/tasks/{forAna.Id}")).StatusCode);
    }

    [Fact]
    public async Task The_Creator_Moves_A_Task_Into_A_Project_Or_Out_Of_It()
    {
        var sales = NewDepartment();
        var (lead, _) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (_, outsiderUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(lead, [anaUser.Id], []);

        var task = await CreateTaskAsync(lead, "Contract", null, outsiderUser.Id);
        // Whoever has it must be in the project first.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(project.Id))).StatusCode);
        await lead.PutApiAsync($"/api/tasks/{task.Id}/assignee", new AssignTaskRequest(anaUser.Id));
        var moved = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(project.Id));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        Assert.Equal(project.Id, (await moved.Content.ReadApiAsync<TaskResponse>())!.Project!.Id);
        // Only its creator moves it.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await ana.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest())).StatusCode);
        var unknown = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        // A distributed task keeps its project.
        var own = await CreateTaskAsync(lead, "Plan", project.Id);
        await lead.PostApiAsync($"/api/tasks/{own.Id}/distribute", new DistributeTaskRequest([anaUser.Id.ToString()]));
        Assert.Equal(HttpStatusCode.Conflict,
            (await lead.PutApiAsync($"/api/tasks/{own.Id}/project", new SetTaskProjectRequest())).StatusCode);

        var outOf = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest());
        Assert.Null((await outOf.Content.ReadApiAsync<TaskResponse>())!.Project);

        // Deleting the project leaves its tasks without one.
        Assert.Equal(HttpStatusCode.NoContent, (await lead.DeleteAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Null((await lead.GetApiAsync<TaskResponse>($"/api/tasks/{own.Id}"))!.Project);
    }

    [Fact]
    public async Task A_Manager_Reassigns_Project_Tasks_Only_To_Its_People()
    {
        var (sales, support) = (NewDepartment(), NewDepartment());
        var (manager, _) = await CreateAsync(UserRole.Manager, sales);
        var (_, anaUser) = await CreateAsync(UserRole.User, sales);
        var (_, danUser) = await CreateAsync(UserRole.User, sales);
        var (_, ionUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(manager, [anaUser.Id, danUser.Id], []);
        var task = await CreateTaskAsync(manager, "Ofertă", project.Id, anaUser.Id);
        var free = await CreateTaskAsync(manager, "Fără proiect", null, anaUser.Id);

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, support);

        // Nothing is given, and the answer says which task is in the way.
        var toIon = await manager.PostApiAsync("/api/team/reassign", new ReassignRequest([task.Id, free.Id], ionUser.Id, null));
        Assert.Equal(HttpStatusCode.BadRequest, toIon.StatusCode);
        var problem = await toIon.Content.ReadApiAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        Assert.Equal([task.Id.ToString()], problem!.Errors["OutsideProject"]);
        Assert.Contains("AssigneeId", problem.Errors.Keys);
        var waiting = (await manager.GetApiAsync<List<ReassignEntry>>("/api/team/reassign"))!.Select(e => e.Task.Id);
        Assert.Contains(free.Id, waiting);

        var toDan = await manager.PostApiAsync("/api/team/reassign", new ReassignRequest([task.Id], danUser.Id, null));
        Assert.Equal(HttpStatusCode.OK, toDan.StatusCode);
    }
}
