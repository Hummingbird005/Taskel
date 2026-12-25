using System.Net;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>Milestones: the steps of a project, the tasks linked to them and their progress.</summary>
[Collection(ApiCollection.Name)]
public class ProjectMilestoneTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = Absences.Today();

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<ProjectDetail> ProjectAsync(HttpClient creator, Guid leadId, Guid[] members)
    {
        var response = await creator.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Proiect {Guid.NewGuid():N}"[..24], null, leadId, null, null, [.. members], []));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    private static async Task<ProjectDetail> AddAsync(HttpClient client, Guid projectId, string name, DateOnly? due)
    {
        var response = await client.PostApiAsync($"/api/projects/{projectId}/milestones", new SaveMilestoneRequest(name, due));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid projectId, Guid? milestoneId,
        Guid? assigneeId = null, DateOnly? due = null)
    {
        var response = await client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, DueDate: due, AssigneeId: assigneeId, ProjectId: projectId, MilestoneId: milestoneId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    [Fact]
    public async Task Milestones_Are_Ordered_By_Date_And_Show_The_Progress_Of_Their_Tasks()
    {
        var sales = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(lead, leadUser.Id, [anaUser.Id]);

        // Only whoever manages the project adds milestones.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await ana.PostApiAsync($"/api/projects/{project.Id}/milestones", new SaveMilestoneRequest("Etapă", null))).StatusCode);
        await AddAsync(lead, project.Id, "Fără termen", null);
        await AddAsync(lead, project.Id, "Lansare", Today.AddDays(20));
        var detail = await AddAsync(lead, project.Id, "Analiză", Today.AddDays(-1));
        Assert.Equal(["Analiză", "Lansare", "Fără termen"], detail.Milestones!.Select(m => m.Name));
        var analysis = detail.Milestones![0];
        var launch = detail.Milestones![1];

        var a = await CreateTaskAsync(lead, "Cerințe", project.Id, analysis.Id, anaUser.Id, Today.AddDays(-2));
        var b = await CreateTaskAsync(lead, "Interviuri", project.Id, analysis.Id, anaUser.Id);
        await CreateTaskAsync(ana, "Materiale", project.Id, launch.Id);
        Assert.Equal(analysis.Id, a.Milestone!.Id);
        Assert.Equal("Analiză", a.Milestone.Name);
        Assert.Equal(HttpStatusCode.OK, (await ana.PostApiAsync($"/api/tasks/{b.Id}/complete", new { })).StatusCode);

        detail = (await lead.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!;
        var got = detail.Milestones!.Single(m => m.Id == analysis.Id);
        Assert.Equal(1, got.Open);
        Assert.Equal(1, got.Completed);
        Assert.Equal(1, got.Overdue);
        Assert.Equal(50, got.Progress);
        Assert.Equal(MilestoneState.Late, got.State);
        Assert.Equal(MilestoneState.Open, detail.Milestones!.Single(m => m.Id == launch.Id).State);

        // Completing the last one makes it done; Echipă → Proiecte shows the next one and no late milestone.
        Assert.Equal(HttpStatusCode.OK, (await ana.PostApiAsync($"/api/tasks/{a.Id}/complete", new { })).StatusCode);
        detail = (await lead.GetApiAsync<ProjectDetail>($"/api/projects/{project.Id}"))!;
        Assert.Equal(MilestoneState.Done, detail.Milestones!.Single(m => m.Id == analysis.Id).State);
        var team = (await lead.GetApiAsync<TeamProjectsResponse>($"/api/team/projects?today={Today:yyyy-MM-dd}"))!;
        var workload = team.Projects.Single(p => p.Id == project.Id);
        Assert.Equal(launch.Id, workload.NextMilestone!.Id);
        Assert.Equal(0, workload.LateMilestones);
    }

    [Fact]
    public async Task A_Late_Milestone_Puts_The_Project_Under_Watch()
    {
        var sales = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, sales);
        var project = await ProjectAsync(lead, leadUser.Id, []);
        var detail = await AddAsync(lead, project.Id, "Etapa 1", Today.AddDays(-3));
        // Enough tasks that one late milestone is the only reason.
        await CreateTaskAsync(lead, "Deschis", project.Id, detail.Milestones![0].Id);
        var team = (await lead.GetApiAsync<TeamProjectsResponse>($"/api/team/projects?today={Today:yyyy-MM-dd}"))!;
        var workload = team.Projects.Single(p => p.Id == project.Id);
        Assert.Equal(1, workload.LateMilestones);
        Assert.Equal(ProjectRisk.Watch, workload.Risk);
        Assert.Equal([ProjectRiskReason.MilestoneLate], workload.RiskReasons);
    }

    [Fact]
    public async Task A_Task_Takes_Only_A_Milestone_Of_Its_Project_And_Loses_It_With_The_Milestone()
    {
        var sales = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var project = await ProjectAsync(lead, leadUser.Id, [anaUser.Id]);
        var other = await ProjectAsync(lead, leadUser.Id, [anaUser.Id]);
        var milestone = (await AddAsync(lead, project.Id, "Etapa 1", null)).Milestones![0];
        var elsewhere = (await AddAsync(lead, other.Id, "Altă etapă", null)).Milestones![0];

        // Not without its project, nor from another project.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await lead.PostApiAsync("/api/tasks", new CreateTaskRequest("Fără proiect", null, MilestoneId: milestone.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.PostApiAsync("/api/tasks",
            new CreateTaskRequest("Alt proiect", null, ProjectId: project.Id, MilestoneId: elsewhere.Id))).StatusCode);

        // The creator sets it later; moving to another project changes it; taking it out clears it.
        var task = await CreateTaskAsync(lead, "Ofertă", project.Id, null, anaUser.Id);
        var set = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(project.Id, milestone.Id));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(milestone.Id, (await set.Content.ReadApiAsync<TaskResponse>())!.Milestone!.Id);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await ana.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(project.Id, null))).StatusCode);
        var moved = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(other.Id, elsewhere.Id));
        Assert.Equal(elsewhere.Id, (await moved.Content.ReadApiAsync<TaskResponse>())!.Milestone!.Id);
        var outside = await lead.PutApiAsync($"/api/tasks/{task.Id}/project", new SetTaskProjectRequest(null, null));
        Assert.Null((await outside.Content.ReadApiAsync<TaskResponse>())!.Milestone);

        // Deleting the milestone leaves its tasks in the project.
        var linked = await CreateTaskAsync(lead, "Legat", project.Id, milestone.Id);
        var deleted = await lead.DeleteAsync($"/api/projects/{project.Id}/milestones/{milestone.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Empty((await deleted.Content.ReadApiAsync<ProjectDetail>())!.Milestones!);
        var after = (await lead.GetApiAsync<TaskResponse>($"/api/tasks/{linked.Id}"))!;
        Assert.Equal(project.Id, after.Project!.Id);
        Assert.Null(after.Milestone);

        // A closed project's milestones do not change.
        Assert.Equal(HttpStatusCode.OK, (await lead.PostApiAsync($"/api/projects/{project.Id}/close", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await lead.PostApiAsync($"/api/projects/{project.Id}/milestones", new SaveMilestoneRequest("Târziu", null))).StatusCode);
    }
}
