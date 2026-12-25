using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>What administrators may do, and only under /api/admin: in Taskel itself they are what their role says.</summary>
[Collection(ApiCollection.Name)]
public class AdminRightsTests(TaskelApiFactory factory)
{
    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, UserResponse User)> PersonAsync(UserRole role, string? department = null)
    {
        var person = await factory.CreateUserAsync();
        await factory.SetRoleAsync(person.User.Id, role, department);
        return person;
    }

    private static async Task<TaskResponse> TaskAsync(HttpClient client, string title, Guid? assigneeId = null, Guid? projectId = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: assigneeId, ProjectId: projectId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task<ProjectDetail> ProjectAsync(HttpClient client, params Guid[] members)
    {
        var response = await client.PostApiAsync("/api/projects", new SaveProjectRequest(Unique("Proiect"), null, null, null, null, [.. members], []));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    [Fact]
    public async Task The_Pages_Of_The_Administration_Are_Only_For_Administrators()
    {
        var (manager, _) = await PersonAsync(UserRole.Manager, Unique("D"));
        var someone = Guid.NewGuid();
        foreach (var path in new[]
                 {
                     "groups", $"groups/{someone}", "groups/candidates", "projects", "reassign", "reassign/creators", "reassign/departments",
                     $"reassign/tasks/{someone}/attachments/{someone}"
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"/api/admin/{path}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"/api/admin/{path}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostApiAsync("/api/admin/groups", new SaveGroupRequest(Unique("G"), []))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutApiAsync($"/api/admin/projects/{someone}/lead", new ChangeLeadRequest(someone))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostApiAsync("/api/admin/reassign", new ReassignRequest([someone], someone, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostApiAsync("/api/admin/reassign/creator", new CreatorRequest([someone], someone, null))).StatusCode);
    }

    [Fact]
    public async Task In_Taskel_An_Administrator_Is_What_Their_Role_Says()
    {
        var (sales, support) = (Unique("Vânzări"), Unique("Suport"));
        var (admin, adminUser) = await PersonAsync(UserRole.Admin, sales);
        var (ana, anaUser) = await PersonAsync(UserRole.User, sales);
        var (boss, _) = await PersonAsync(UserRole.Manager, support);
        var task = await TaskAsync(ana, "Al Anei");
        var project = await ProjectAsync(boss);

        // An ordinary user: no team, no groups to manage, no projects they are not in, no one else's tasks.
        foreach (var path in new[] { "team", "team/tasks", "team/projects", "team/reassign", "team/archive", $"team/members/{anaUser.Id}/tasks", "groups/candidates" })
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/{path}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostApiAsync("/api/groups", new SaveGroupRequest(Unique("G"), []))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{project.Id}/files")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/tasks/{task.Id}")).StatusCode);

        // A manager too: their own department, and only that.
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == adminUser.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Manager)));
        Assert.Contains((await admin.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!, t => t.Id == task.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/team?department={Uri.EscapeDataString(support)}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/admin/users")).StatusCode);
    }

    [Fact]
    public async Task A_New_Lead_Takes_Over_The_Project_And_The_Old_One_Stays_In_It()
    {
        var (admin, _) = await PersonAsync(UserRole.Admin);
        var (boss, bossUser) = await PersonAsync(UserRole.Manager, Unique("D"));
        var (ana, anaUser) = await PersonAsync(UserRole.User);
        var project = await ProjectAsync(boss);
        var task = await TaskAsync(boss, "Al responsabilului", projectId: project.Id);
        var url = $"/api/admin/projects/{project.Id}/lead";

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutApiAsync(url, new ChangeLeadRequest(Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutApiAsync(url, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutApiAsync($"/api/admin/projects/{Guid.NewGuid()}/lead", new ChangeLeadRequest(anaUser.Id))).StatusCode);

        var response = await admin.PutApiAsync(url, new ChangeLeadRequest(anaUser.Id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(anaUser.Id, (await response.Content.ReadApiAsync<AdminProject>())!.Lead!.Id);

        var seen = (await ana.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!;
        Assert.True(seen.CanManage);
        Assert.Equal([bossUser.Id], seen.Members.Select(m => m.Id));
        // Their task stays with them.
        Assert.Contains((await boss.GetApiAsync<List<TaskResponse>>("/api/tasks"))!, t => t.Id == task.Id);
        // The same lead again changes nothing.
        Assert.Equal(1, (await (await admin.PutApiAsync(url, new ChangeLeadRequest(anaUser.Id))).Content.ReadApiAsync<AdminProject>())!.MemberCount);
    }

    [Fact]
    public async Task Only_What_Waits_To_Be_Reassigned_Can_Be_Read_And_Only_While_It_Waits()
    {
        var sales = Unique("Vânzări");
        var (admin, _) = await PersonAsync(UserRole.Admin);
        var (ana, anaUser) = await PersonAsync(UserRole.User, sales);
        var (dan, danUser) = await PersonAsync(UserRole.User, sales);
        var held = await TaskAsync(ana, "Raport");
        var asked = await TaskAsync(ana, "Verifică", danUser.Id);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent("conținut"u8.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(content, "file", "nota.txt");
        var uploaded = await ana.PostAsync($"/api/tasks/{held.Id}/attachments", form);
        Assert.True(uploaded.IsSuccessStatusCode);
        var file = (await uploaded.Content.ReadApiAsync<AttachmentResponse>())!;
        var download = $"/api/admin/reassign/tasks/{held.Id}/attachments/{file.Id}";
        var list = $"/api/admin/reassign?department={Uri.EscapeDataString(sales.ToUpperInvariant())}";

        Assert.Empty((await admin.GetApiAsync<List<ReassignEntry>>(list))!);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(download)).StatusCode);

        (await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null)).EnsureSuccessStatusCode();
        var waiting = Assert.Single((await admin.GetApiAsync<List<WaitingDepartment>>("/api/admin/reassign/departments"))!, d => d.Department == sales);
        Assert.Equal((2, false), (waiting.Count, waiting.HasManager));
        Assert.Equal([held.Id], (await admin.GetApiAsync<List<ReassignEntry>>(list))!.Select(e => e.Task.Id));
        Assert.Equal("conținut", await admin.GetStringAsync(download));

        // To anyone, whatever their department; the creator as well.
        var (eve, eveUser) = await PersonAsync(UserRole.User, Unique("Suport"));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostApiAsync("/api/admin/reassign", new ReassignRequest([held.Id], eveUser.Id, null))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostApiAsync("/api/admin/reassign/creator", new CreatorRequest([asked.Id], eveUser.Id, null))).StatusCode);
        Assert.Equal(new[] { held.Id, asked.Id }.Order(), (await eve.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).Order());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(download)).StatusCode);
        Assert.DoesNotContain((await admin.GetApiAsync<List<WaitingDepartment>>("/api/admin/reassign/departments"))!, d => d.Department == sales);
        // What someone still holds is not the administrators' to take.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostApiAsync("/api/admin/reassign", new ReassignRequest([asked.Id], eveUser.Id, null))).StatusCode);
        Assert.Contains((await dan.GetApiAsync<List<TaskResponse>>("/api/tasks"))!, t => t.Id == asked.Id);
    }
}
