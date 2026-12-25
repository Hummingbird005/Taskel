using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>A project's emails (idea f): to whoever joins it, and the lead's weekly summary.</summary>
[Collection(ApiCollection.Name)]
public class ProjectEmailTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private async Task<IReadOnlyList<EmailMessage>> WaitForAsync(string address, int count)
    {
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(address).Count < count; i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(address);
    }

    [Fact]
    public async Task Whoever_Joins_A_Project_Is_Told_Once_And_The_One_Who_Added_Them_Is_Not()
    {
        var department = NewDepartment();
        var (creator, creatorUser) = await CreateAsync(UserRole.Manager, department);
        var (_, leadUser) = await CreateAsync(UserRole.User, department);
        var (_, anaUser) = await CreateAsync(UserRole.User, department);
        var (_, danUser) = await CreateAsync(UserRole.User, department);
        var (_, eveUser) = await CreateAsync(UserRole.User, department);
        var (_, newUser) = await CreateAsync(UserRole.User, department);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var group = (await (await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest($"Ofertare {Guid.NewGuid():N}"[..20], [danUser.Id])))
            .Content.ReadApiAsync<GroupDetail>())!;

        var name = $"Lansare {Guid.NewGuid():N}"[..20];
        var created = await creator.PostApiAsync("/api/projects",
            new SaveProjectRequest(name, "Noua ofertă\npentru clienții mari", leadUser.Id, null, new DateOnly(2027, 3, 31), [anaUser.Id], [group.Id]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = (await created.Content.ReadApiAsync<ProjectDetail>())!;

        var lead = Assert.Single(await WaitForAsync(leadUser.Email, 1));
        Assert.Equal($"Ești responsabilul proiectului {name}", lead.Subject);
        var ana = Assert.Single(await WaitForAsync(anaUser.Email, 1));
        Assert.Equal($"Faci parte din proiectul {name}", ana.Subject);
        Assert.Contains("te-a adăugat în proiectul", ana.Body);
        Assert.Contains("Noua ofertă", ana.Body);
        Assert.Contains($"https://taskel.test.invalid/?project={project.Id}", ana.Body);
        Assert.Contains("31 mar. 2027", ana.HtmlBody);
        var dan = Assert.Single(await WaitForAsync(danUser.Email, 1));
        Assert.Contains($"a adăugat grupul {group.Name}", dan.Body);
        Assert.Empty(factory.Emails.NotificationsTo(creatorUser.Email));

        // A change tells only who is new; replacing someone tells the one who comes in.
        Assert.Equal(HttpStatusCode.OK, (await creator.PutApiAsync($"/api/projects/{project.Id}",
            new SaveProjectRequest(name, null, leadUser.Id, null, null, [anaUser.Id, eveUser.Id], [group.Id]))).StatusCode);
        Assert.Single(await WaitForAsync(eveUser.Email, 1));
        Assert.Equal(HttpStatusCode.OK, (await creator.PostApiAsync($"/api/projects/{project.Id}/replace",
            new ReplaceMemberRequest(anaUser.Id, newUser.Id))).StatusCode);
        Assert.Single(await WaitForAsync(newUser.Email, 1));
        await Task.Delay(200);
        Assert.Single(factory.Emails.NotificationsTo(anaUser.Email));
        Assert.Single(factory.Emails.NotificationsTo(danUser.Email));
        Assert.Single(factory.Emails.NotificationsTo(leadUser.Email));
    }

    [Fact]
    public async Task The_Lead_Gets_The_Week_Once_And_Only_When_There_Is_Something_To_Tell()
    {
        var department = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, department);
        var (ana, anaUser) = await CreateAsync(UserRole.User, department);
        var (_, quietLeadUser) = await CreateAsync(UserRole.Manager, department);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ProjectNotifier.Zone));

        var name = $"Săptămâna {Guid.NewGuid():N}"[..20];
        var project = (await (await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest(name, null, leadUser.Id, null, null, [anaUser.Id], []))).Content.ReadApiAsync<ProjectDetail>())!;
        var quiet = (await (await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Liniște {Guid.NewGuid():N}"[..20], null, quietLeadUser.Id, null, null, [], []))).Content.ReadApiAsync<ProjectDetail>())!;
        var withMilestone = await lead.PostApiAsync($"/api/projects/{project.Id}/milestones", new SaveMilestoneRequest("Analiză", today.AddDays(-1)));
        var milestone = (await withMilestone.Content.ReadApiAsync<ProjectDetail>())!.Milestones![0];

        async Task<TaskResponse> TaskAsync(string title, DateOnly? due, Guid? milestoneId = null)
        {
            var response = await lead.PostApiAsync("/api/tasks",
                new CreateTaskRequest(title, null, DueDate: due, AssigneeId: anaUser.Id, ProjectId: project.Id, MilestoneId: milestoneId));
            return (await response.Content.ReadApiAsync<TaskResponse>())!;
        }
        await TaskAsync("Prețuri întârziate", today.AddDays(-3), milestone.Id);
        await TaskAsync("Prezentare joi", today.AddDays(3));
        await TaskAsync("Peste o lună", today.AddDays(30));
        var done = await TaskAsync("Brief trimis", today.AddDays(-1));
        Assert.Equal(HttpStatusCode.OK, (await ana.PostApiAsync($"/api/tasks/{done.Id}/complete", new { response = "Gata" })).StatusCode);

        // Both projects were started before this week; the summaries go out once.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TaskelDbContext>();
            await db.Projects.Where(p => p.Id == project.Id || p.Id == quiet.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTime.UtcNow.AddDays(-30)));
        }
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ProjectNotifier>().SendWeeklyAsync(DateTime.UtcNow);

        var weekly = Assert.Single(await WaitForAsync(leadUser.Email, 1), m => m.Subject.StartsWith("Săptămâna"));
        Assert.Equal($"Săptămâna în proiectul {name}", weekly.Subject);
        Assert.Contains("Un task finalizat în ultima săptămână, un task întârziat, un task cu termen în următoarele 7 zile, o etapă întârziată.", weekly.Body);
        Assert.Contains("Prețuri întârziate", weekly.Body);
        Assert.Contains("Prezentare joi", weekly.Body);
        Assert.Contains("Brief trimis", weekly.Body);
        Assert.DoesNotContain("Peste o lună", weekly.Body);
        Assert.Contains("Analiză", weekly.HtmlBody);
        Assert.Contains(anaUser.DisplayName ?? anaUser.Email, weekly.Body);

        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ProjectNotifier>().SendWeeklyAsync(DateTime.UtcNow);
        await Task.Delay(200);
        Assert.Single(factory.Emails.NotificationsTo(leadUser.Email), m => m.Subject.StartsWith("Săptămâna"));
        Assert.DoesNotContain(factory.Emails.NotificationsTo(quietLeadUser.Email), m => m.Subject.StartsWith("Săptămâna"));
    }

    [Theory]
    [InlineData("2026-12-21T05:59:00Z", "2026-12-14T06:00:00Z")] // Monday 07:59 in Romania: still last week
    [InlineData("2026-12-21T06:00:00Z", "2026-12-21T06:00:00Z")] // Monday 08:00
    [InlineData("2026-12-27T21:00:00Z", "2026-12-21T06:00:00Z")] // Sunday night
    [InlineData("2026-07-06T05:30:00Z", "2026-07-06T05:00:00Z")] // summer time: 08:00 is 05:00 UTC
    public void The_Week_Starts_On_Monday_Morning_In_Romania(string now, string start)
    {
        if (ProjectNotifier.Zone == TimeZoneInfo.Utc) return;
        var parse = (string s) => DateTime.Parse(s, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        Assert.Equal(parse(start), ProjectNotifier.WeekStart(parse(now)));
    }
}
