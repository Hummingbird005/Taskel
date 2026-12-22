using System.Net;
using Taskel.Api.Controllers;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>
/// A task belongs to the department of the person responsible for it; completed, it stays there. A manager keeps
/// the work done in their department, also when the people who did it move to another one.
/// </summary>
[Collection(ApiCollection.Name)]
public class DepartmentArchiveTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid? assigneeId = null, string? notes = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, notes, null, TaskPriority.Medium, AssigneeId: assigneeId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task CompleteAsync(HttpClient client, Guid taskId) =>
        Assert.Equal(HttpStatusCode.OK, (await client.PostApiAsync($"/api/tasks/{taskId}/complete", new { })).StatusCode);

    private static async Task<TaskArchivePage> ArchiveAsync(HttpClient client, string query = "") =>
        (await client.GetApiAsync<TaskArchivePage>($"/api/team/archive{query}"))!;

    [Fact]
    public async Task Work_Done_In_A_Department_Stays_There_When_The_Person_Moves()
    {
        var (sales, accounting) = (NewDepartment(), NewDepartment());
        var (salesManager, _) = await CreateAsync(UserRole.Manager, sales);
        var (accountingManager, _) = await CreateAsync(UserRole.Manager, accounting);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);

        var done = await CreateTaskAsync(ana, "Ofertă trimisă");
        await CompleteAsync(ana, done.Id);
        var open = await CreateTaskAsync(ana, "Raport în lucru");
        var given = await CreateTaskAsync(salesManager, "Dat de manager", anaUser.Id);

        await factory.SetRoleAsync(anaUser.Id, UserRole.User, accounting);

        // The completed task stays in Sales; the open ones go with Ana to Accounting.
        var salesArchive = await ArchiveAsync(salesManager);
        Assert.Equal([done.Id], salesArchive.Tasks.Select(t => t.Id));
        Assert.Empty((await ArchiveAsync(accountingManager)).Tasks);

        var salesTasks = (await salesManager.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!;
        Assert.Equal([done.Id], salesTasks.Select(t => t.Id));
        var accountingTasks = (await accountingManager.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!;
        Assert.Equal(new[] { open.Id, given.Id }.Order(), accountingTasks.Select(t => t.Id).Order());

        // Sales still counts what Ana completed there, and lists her among the archive's people, as moved.
        var salesTeam = (await salesManager.GetApiAsync<TeamResponse>($"/api/team?today={Today:yyyy-MM-dd}"))!;
        Assert.DoesNotContain(salesTeam.Members, m => m.User.Id == anaUser.Id);
        Assert.Equal(1, salesTeam.Totals.CompletedLast7Days);
        Assert.Equal(0, salesTeam.Totals.Open);
        var people = (await salesManager.GetApiAsync<List<ArchivePerson>>("/api/team/archive/people"))!;
        var former = Assert.Single(people, p => p.User.Id == anaUser.Id);
        Assert.False(former.IsMember);
        Assert.Equal(accounting, former.Department);

        // Each manager reads only what Ana did in their own department, files included.
        var inSales = (await salesManager.GetApiAsync<List<TaskResponse>>($"/api/team/members/{anaUser.Id}/tasks"))!;
        Assert.Equal([done.Id], inSales.Select(t => t.Id));
        var inAccounting = (await accountingManager.GetApiAsync<List<TaskResponse>>($"/api/team/members/{anaUser.Id}/tasks"))!;
        Assert.DoesNotContain(inAccounting, t => t.Id == done.Id);
        Assert.Equal(2, inAccounting.Count);

        // A task completed in Accounting goes to Accounting's archive.
        await CompleteAsync(ana, open.Id);
        Assert.Equal([open.Id], (await ArchiveAsync(accountingManager)).Tasks.Select(t => t.Id));
        Assert.Equal([done.Id], (await ArchiveAsync(salesManager)).Tasks.Select(t => t.Id));
    }

    [Fact]
    public async Task A_Task_Takes_The_Department_Of_Whoever_Holds_It_Until_It_Is_Completed()
    {
        var (sales, accounting) = (NewDepartment(), NewDepartment());
        var (salesManager, _) = await CreateAsync(UserRole.Manager, sales);
        var (accountingManager, _) = await CreateAsync(UserRole.Manager, accounting);
        var (ana, _) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, accounting);

        // Created in Sales, given to someone in Accounting: it is Accounting's work now.
        var task = await CreateTaskAsync(ana, "Factura clientului", danUser.Id);
        Assert.Empty((await salesManager.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!);
        Assert.Single((await accountingManager.GetApiAsync<List<TaskResponse>>("/api/team/tasks"))!);

        await CompleteAsync(dan, task.Id);
        Assert.Equal([task.Id], (await ArchiveAsync(accountingManager)).Tasks.Select(t => t.Id));
        Assert.Empty((await ArchiveAsync(salesManager)).Tasks);
    }

    [Fact]
    public async Task The_Archive_Is_Paged_Filtered_By_Person_Searched_And_For_Managers_Only()
    {
        var department = NewDepartment();
        var (manager, _) = await CreateAsync(UserRole.Manager, department);
        var (ana, anaUser) = await CreateAsync(UserRole.User, department);
        var (dan, danUser) = await CreateAsync(UserRole.User, department);
        var (admin, _) = await CreateAsync(UserRole.Admin, null);
        var (otherManager, _) = await CreateAsync(UserRole.Manager, NewDepartment());

        for (var i = 0; i < TeamController.ArchivePageSize + 2; i++)
        {
            var task = await CreateTaskAsync(ana, $"Comanda {i:00}", notes: i == 7 ? "Discount 50% pentru client" : null);
            await CompleteAsync(ana, task.Id);
            await factory.SetCompletedAtAsync(task.Id, DateTime.UtcNow.AddDays(-100).AddMinutes(i));
        }
        var dans = await CreateTaskAsync(dan, "Inventar");
        await CompleteAsync(dan, dans.Id);

        var first = await ArchiveAsync(manager);
        Assert.Equal(TeamController.ArchivePageSize, first.Tasks.Count);
        Assert.Equal(dans.Id, first.Tasks[0].Id);
        Assert.NotNull(first.Next);
        var second = await ArchiveAsync(manager, $"?before={Uri.EscapeDataString(first.Next!.Value.ToString("O"))}");
        var all = first.Tasks.Concat(second.Tasks).Select(t => t.Id).Distinct().ToList();
        Assert.Equal(TeamController.ArchivePageSize + 3, all.Count);
        Assert.Null(second.Next);

        Assert.Equal([dans.Id], (await ArchiveAsync(manager, $"?person={danUser.Id}")).Tasks.Select(t => t.Id));
        Assert.Equal(TeamController.ArchivePageSize, (await ArchiveAsync(manager, $"?person={anaUser.Id}")).Tasks.Count);
        var found = await ArchiveAsync(manager, "?search=" + Uri.EscapeDataString("50%"));
        Assert.Equal("Comanda 07", Assert.Single(found.Tasks).Title);

        Assert.Equal(HttpStatusCode.Forbidden, (await ana.GetAsync("/api/team/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await otherManager.GetAsync($"/api/team/archive?department={Uri.EscapeDataString(department)}")).StatusCode);
        Assert.Empty((await ArchiveAsync(otherManager)).Tasks);
        var byAdmin = await ArchiveAsync(admin, $"?department={Uri.EscapeDataString(department.ToUpperInvariant())}");
        Assert.Equal(TeamController.ArchivePageSize, byAdmin.Tasks.Count);
    }
}
