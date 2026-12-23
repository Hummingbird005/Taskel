using System.Net;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>Echipă → Proiecte: each project's workload and risk, and the project filter on the team's figures.</summary>
[Collection(ApiCollection.Name)]
public class ProjectWorkloadTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? projectId, Guid? assigneeId, DateOnly? due)
    {
        var response = await client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, DueDate: due, AssigneeId: assigneeId, ProjectId: projectId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task<ProjectDetail> ProjectAsync(HttpClient creator, Guid? leadId, Guid[] members, DateOnly? end = null)
    {
        var response = await creator.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Proiect {Guid.NewGuid():N}"[..24], null, leadId, null, end, [.. members], []));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    [Theory]
    [InlineData(5, 0, 5, null, ProjectRisk.None)]
    [InlineData(10, 1, 0, null, ProjectRisk.Watch)]
    [InlineData(10, 3, 0, null, ProjectRisk.High)]
    [InlineData(4, 1, 0, null, ProjectRisk.High)]
    [InlineData(1, 0, 9, -1, ProjectRisk.High)]
    [InlineData(5, 0, 5, 5, ProjectRisk.High)]
    [InlineData(4, 0, 6, 10, ProjectRisk.Watch)]
    [InlineData(2, 0, 8, 5, ProjectRisk.None)]
    [InlineData(0, 0, 10, -5, ProjectRisk.None)]
    public void Risk_Follows_The_Rule_In_The_Manual(int open, int overdue, int completed, int? daysLeft, ProjectRisk expected)
    {
        Assert.Equal(expected, ProjectRisks.Assess(open, overdue, completed, daysLeft).Risk);
    }

    [Fact]
    public async Task A_Manager_Sees_Their_Departments_Part_And_The_Lead_The_Whole_Project()
    {
        var sales = NewDepartment();
        var support = NewDepartment();
        var (salesManager, salesManagerUser) = await CreateAsync(UserRole.Manager, sales);
        var (supportManager, _) = await CreateAsync(UserRole.Manager, support);
        var (_, anaUser) = await CreateAsync(UserRole.User, sales);
        var (_, danUser) = await CreateAsync(UserRole.User, support);
        var (user, _) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(salesManager, salesManagerUser.Id, [anaUser.Id, danUser.Id], Today.AddDays(5));

        await CreateTaskAsync(salesManager, "Întârziat Ana", project.Id, anaUser.Id, Today.AddDays(-2));
        await CreateTaskAsync(salesManager, "Ana, curând", project.Id, anaUser.Id, Today.AddDays(2));
        var danTask = await CreateTaskAsync(salesManager, "Dan, curând", project.Id, danUser.Id, Today.AddDays(1));
        var done = await CreateTaskAsync(salesManager, "Gata", project.Id, null, Today);
        Assert.Equal(HttpStatusCode.OK, (await salesManager.PostApiAsync($"/api/tasks/{done.Id}/complete", new { })).StatusCode);
        await CreateTaskAsync(salesManager, "În afara proiectului", null, anaUser.Id, Today.AddDays(-3));

        // The lead: the whole project, both departments.
        var lead = (await salesManager.GetApiAsync<TeamProjectsResponse>($"/api/team/projects?today={Today:yyyy-MM-dd}"))!;
        var whole = lead.Projects.Single(p => p.Id == project.Id);
        Assert.Null(whole.Department);
        Assert.Equal(3, whole.Open);
        Assert.Equal(1, whole.Overdue);
        Assert.Equal(1, whole.Completed);
        Assert.Equal(25, whole.Progress);
        Assert.Equal(5, whole.DaysLeft);
        // 3 of 4 open with 5 days left, and one overdue: high.
        Assert.Equal(ProjectRisk.High, whole.Risk);
        Assert.Contains(ProjectRiskReason.Overdue, whole.RiskReasons);
        Assert.Contains(ProjectRiskReason.EndNear, whole.RiskReasons);
        Assert.Equal(["Dan, curând", "Ana, curând"], whole.Upcoming.Select(t => t.Title));
        Assert.Equal(2, whole.People.Single(p => p.User.Id == anaUser.Id).Open);
        Assert.Contains(whole.People, p => p.User.Id == danUser.Id);

        // The other department's manager, not in the project: only Dan's task.
        var other = (await supportManager.GetApiAsync<TeamProjectsResponse>($"/api/team/projects?today={Today:yyyy-MM-dd}"))!;
        var part = other.Projects.Single(p => p.Id == project.Id);
        Assert.Equal(support, part.Department);
        Assert.Equal(1, part.Open);
        Assert.Equal(0, part.Overdue);
        Assert.Equal([danTask.Id], part.Upcoming.Select(t => t.Id));
        Assert.Equal([danUser.Id], part.People.Select(p => p.User.Id));

        // Not for people without a manager's role; closed projects only when asked.
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/team/projects")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await salesManager.PostApiAsync($"/api/projects/{project.Id}/close", new { })).StatusCode);
        Assert.DoesNotContain((await salesManager.GetApiAsync<TeamProjectsResponse>("/api/team/projects"))!.Projects, p => p.Id == project.Id);
        var withClosed = (await salesManager.GetApiAsync<TeamProjectsResponse>("/api/team/projects?closed=true"))!;
        Assert.Equal(ProjectRisk.None, withClosed.Projects.Single(p => p.Id == project.Id).Risk);
    }

    [Fact]
    public async Task The_Team_Figures_And_Calendar_Can_Show_One_Project()
    {
        var sales = NewDepartment();
        var (manager, managerUser) = await CreateAsync(UserRole.Manager, sales);
        var (_, anaUser) = await CreateAsync(UserRole.User, sales);
        var (outsider, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var project = await ProjectAsync(manager, managerUser.Id, [anaUser.Id]);
        await CreateTaskAsync(manager, "În proiect", project.Id, anaUser.Id, Today.AddDays(1));
        await CreateTaskAsync(manager, "În afara lui", null, anaUser.Id, Today.AddDays(1));

        var all = (await manager.GetApiAsync<TeamResponse>("/api/team"))!;
        var only = (await manager.GetApiAsync<TeamResponse>($"/api/team?projectId={project.Id}"))!;
        Assert.Equal(2, all.Members.Single(m => m.User.Id == anaUser.Id).Stats.Open);
        Assert.Equal(1, only.Members.Single(m => m.User.Id == anaUser.Id).Stats.Open);
        Assert.Equal(1, only.Totals.Open);

        var range = $"from={Today:yyyy-MM-dd}&to={Today.AddDays(6):yyyy-MM-dd}";
        var calendar = (await manager.GetApiAsync<TeamCalendarResponse>($"/api/team/calendar?{range}&projectId={project.Id}"))!;
        Assert.Equal(["În proiect"], calendar.Members.Single(m => m.User.Id == anaUser.Id).Tasks.Select(t => t.Title));

        // A project the caller cannot see is not found.
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/team?projectId={project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/team/calendar?{range}&projectId={project.Id}")).StatusCode);
    }
}
