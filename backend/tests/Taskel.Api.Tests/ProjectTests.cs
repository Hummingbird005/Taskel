using System.Net;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>Projects: who creates them, who sees and manages them, their people and groups.</summary>
[Collection(ApiCollection.Name)]
public class ProjectTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static string NewName() => $"Proiect {Guid.NewGuid():N}"[..24];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static SaveProjectRequest Request(string name, Guid[]? members = null, Guid[]? groups = null, Guid? lead = null) =>
        new(name, "Lansarea noii oferte.", lead, new DateOnly(2027, 1, 10), new DateOnly(2027, 3, 31), [.. members ?? []], [.. groups ?? []]);

    private static async Task<ProjectDetail> CreatedAsync(HttpClient client, SaveProjectRequest request)
    {
        var response = await client.PostApiAsync("/api/projects", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    private static async Task<List<ProjectListItem>> ListAsync(HttpClient client, string query = "") =>
        (await client.GetApiAsync<List<ProjectListItem>>($"/api/projects{query}"))!;

    [Fact]
    public async Task The_Proiecte_Role_Goes_With_Any_Other_And_Managers_Have_It()
    {
        var (user, userAccount) = await CreateAsync(UserRole.User, NewDepartment());
        var (manager, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (admin, _) = await CreateAsync(UserRole.Admin, null);

        Assert.False((await user.GetApiAsync<UserResponse>("/api/auth/me"))!.CanCreateProjects);
        Assert.True((await manager.GetApiAsync<UserResponse>("/api/auth/me"))!.CanCreateProjects);
        Assert.False((await admin.GetApiAsync<UserResponse>("/api/auth/me"))!.CanCreateProjects);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostApiAsync("/api/projects", Request(NewName()))).StatusCode);
        await CreatedAsync(manager, Request(NewName()));

        // Given on top of the role the person has; the role stays.
        var response = await admin.PutApiAsync($"/api/admin/users/{userAccount.Id}",
            new UpdateUserRequest(UserRole.User, userAccount.Department, CanManageProjects: true));
        var updated = (await response.Content.ReadApiAsync<AdminUserResponse>())!;
        Assert.True(updated.CanManageProjects);
        Assert.Equal(UserRole.User, updated.Role);
        var me = (await user.GetApiAsync<UserResponse>("/api/auth/me"))!;
        Assert.True(me.CanCreateProjects);
        Assert.Equal(UserRole.User, me.Role);
        var project = await CreatedAsync(user, Request(NewName()));
        Assert.Equal(userAccount.Id, project.Lead!.Id);
        Assert.True(project.CanManage);

        // Left out of the request, it stays as it is.
        await admin.PutApiAsync($"/api/admin/users/{userAccount.Id}", new UpdateUserRequest(UserRole.User, "Altul"));
        Assert.True((await user.GetApiAsync<UserResponse>("/api/auth/me"))!.CanCreateProjects);
    }

    [Fact]
    public async Task People_See_The_Projects_They_Are_In_And_Managers_Those_Of_Their_Department()
    {
        var sales = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (outsider, _) = await CreateAsync(UserRole.User, NewDepartment());
        var (salesManager, _) = await CreateAsync(UserRole.Manager, sales);
        var (otherManager, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var groupResponse = await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Grup {Guid.NewGuid():N}"[..20], [danUser.Id]));
        var group = (await groupResponse.Content.ReadApiAsync<GroupDetail>())!;

        var project = await CreatedAsync(lead, Request(NewName(), [anaUser.Id], [group.Id]));
        Assert.Equal(3, project.PeopleCount);
        Assert.Equal([group.Id], project.Groups.Select(g => g.Id));

        Assert.Contains(await ListAsync(ana), p => p.Id == project.Id && p.IsMember && !p.CanManage);
        Assert.Contains(await ListAsync(dan), p => p.Id == project.Id && p.IsMember);
        Assert.True((await dan.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!.IsMember);
        Assert.DoesNotContain(await ListAsync(outsider), p => p.Id == project.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Contains(await ListAsync(salesManager), p => p.Id == project.Id && !p.IsMember && !p.CanManage);
        Assert.DoesNotContain(await ListAsync(otherManager), p => p.Id == project.Id);
        // An administrator who is not in it: only on their own page.
        Assert.DoesNotContain(await ListAsync(admin), p => p.Id == project.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/projects/{project.Id}")).StatusCode);

        // Only the lead and the creator change it.
        var rename = Request(project.Name + " 2", [anaUser.Id, danUser.Id], []);
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PutApiAsync($"/api/projects/{project.Id}", rename)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await salesManager.PutApiAsync($"/api/projects/{project.Id}", rename)).StatusCode);
        var response = await lead.PutApiAsync($"/api/projects/{project.Id}", rename);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var renamed = (await response.Content.ReadApiAsync<ProjectDetail>())!;
        Assert.Equal(2, renamed.Members.Count);
        Assert.Empty(renamed.Groups);
        Assert.Equal(leadUser.Id, renamed.Lead!.Id);
    }

    [Fact]
    public async Task A_Project_Is_Checked_Closed_Reopened_And_Deleted()
    {
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (ana, anaUser) = await CreateAsync(UserRole.User, NewDepartment());
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var project = await CreatedAsync(lead, Request(NewName(), [anaUser.Id]));

        // A name taken (any case), a lead or member who does not exist, an end before the start.
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/projects", Request(project.Name.ToUpperInvariant()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/projects", Request(NewName(), [Guid.NewGuid()]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/projects", Request(NewName(), lead: Guid.NewGuid()))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/projects",
            Request(NewName()) with { StartDate = new DateOnly(2027, 5, 1), EndDate = new DateOnly(2027, 4, 1) })).StatusCode);

        // Closing and reopening.
        Assert.Equal(HttpStatusCode.Forbidden, (await ana.PostAsync($"/api/projects/{project.Id}/close", null)).StatusCode);
        var closed = (await (await lead.PostAsync($"/api/projects/{project.Id}/close", null)).Content.ReadApiAsync<ProjectDetail>())!;
        Assert.Equal(ProjectStatus.Closed, closed.Status);
        Assert.NotNull(closed.ClosedAt);
        Assert.Contains(await ListAsync(ana, "?status=closed"), p => p.Id == project.Id);
        Assert.DoesNotContain(await ListAsync(ana, "?status=active"), p => p.Id == project.Id);
        var reopened = (await (await lead.PostAsync($"/api/projects/{project.Id}/reopen", null)).Content.ReadApiAsync<ProjectDetail>())!;
        Assert.Equal(ProjectStatus.Active, reopened.Status);
        Assert.Null(reopened.ClosedAt);

        // Leaving the organization takes people out of their projects, and leaves a project they led without a lead.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null)).StatusCode);
        Assert.Empty((await lead.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!.Members);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/admin/users/{leadUser.Id}/leave", null)).StatusCode);

        // Nobody can change it now; the administrator gives it a lead, who can.
        var orphan = Assert.Single((await admin.GetApiAsync<List<AdminProject>>("/api/admin/projects"))!, p => p.Id == project.Id);
        Assert.Null(orphan.Lead);
        var (dan, danUser) = await CreateAsync(UserRole.User, NewDepartment());
        Assert.Equal(HttpStatusCode.OK, (await admin.PutApiAsync($"/api/admin/projects/{project.Id}/lead", new ChangeLeadRequest(danUser.Id))).StatusCode);
        Assert.Equal(danUser.Id, (await dan.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!.Lead!.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await dan.DeleteAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await dan.GetAsync($"/api/projects/{project.Id}")).StatusCode);
    }
}
