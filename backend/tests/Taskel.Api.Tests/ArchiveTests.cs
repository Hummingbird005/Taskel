using System.Net;
using Taskel.Api.Controllers;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>
/// The task list holds open tasks and those completed recently; older completed tasks are read from the archive,
/// a page at a time, newest first.
/// </summary>
[Collection(ApiCollection.Name)]
public class ArchiveTests(TaskelApiFactory factory)
{
    private static async Task<TaskResponse> CreateAsync(HttpClient client, string title, Guid? assigneeId = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: assigneeId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private async Task<TaskResponse> CompletedAsync(HttpClient client, string title, int daysAgo)
    {
        var task = await CreateAsync(client, title);
        Assert.Equal(HttpStatusCode.OK, (await client.PostApiAsync($"/api/tasks/{task.Id}/complete", new CompleteTaskRequest())).StatusCode);
        await factory.SetCompletedAtAsync(task.Id, DateTime.UtcNow.AddDays(-daysAgo));
        return task;
    }

    [Fact]
    public async Task Tasks_Completed_Long_Ago_Leave_The_List_For_The_Archive()
    {
        var (ion, _) = await factory.CreateUserAsync();
        var open = await CreateAsync(ion, "Deschis");
        var recent = await CompletedAsync(ion, "Finalizat ieri", 1);
        var old = await CompletedAsync(ion, "Finalizat demult", TasksController.RecentDays + 5);

        var list = (await ion.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Select(t => t.Id).ToList();
        Assert.Contains(open.Id, list);
        Assert.Contains(recent.Id, list);
        Assert.DoesNotContain(old.Id, list);

        var page = (await ion.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!;
        Assert.Equal([old.Id], page.Tasks.Select(t => t.Id));
        Assert.Equal(TaskAccess.Creator, page.Tasks[0].Access);
        Assert.Null(page.Next);
        // The archived task still opens by its id, as the links in emails do.
        Assert.Equal(HttpStatusCode.OK, (await ion.GetAsync($"/api/tasks/{old.Id}")).StatusCode);
    }

    [Fact]
    public async Task The_Archive_Comes_In_Pages_Newest_First_And_Can_Be_Searched()
    {
        var (ion, _) = await factory.CreateUserAsync();
        var made = new List<TaskResponse>();
        for (var i = 0; i < TasksController.ArchivePageSize + 3; i++)
            made.Add(await CompletedAsync(ion, i == 7 ? "Contract furnizor 50%" : $"Vechi {i}", TasksController.RecentDays + 1 + i));

        var first = (await ion.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!;
        Assert.Equal(TasksController.ArchivePageSize, first.Tasks.Count);
        Assert.Equal(made[0].Id, first.Tasks[0].Id);
        Assert.NotNull(first.Next);

        var second = (await ion.GetApiAsync<TaskArchivePage>($"/api/tasks/archive?before={Uri.EscapeDataString(first.Next!.Value.ToString("O"))}"))!;
        var seen = first.Tasks.Select(t => t.Id).Concat(second.Tasks.Select(t => t.Id)).Distinct().ToList();
        Assert.Equal(made.Select(t => t.Id).OrderBy(id => id), seen.OrderBy(id => id));
        Assert.Null(second.Next);

        // The search matches title and description, and treats % as a character.
        var found = (await ion.GetApiAsync<TaskArchivePage>("/api/tasks/archive?search=furnizor%2050%25"))!;
        Assert.Equal([made[7].Id], found.Tasks.Select(t => t.Id));
        Assert.Empty((await ion.GetApiAsync<TaskArchivePage>("/api/tasks/archive?search=%25%25%25x"))!.Tasks);
    }

    [Fact]
    public async Task The_Archive_Holds_Only_What_The_User_Can_Reach()
    {
        var (ion, _) = await factory.CreateUserAsync();
        var (maria, mariaUser) = await factory.CreateUserAsync();
        var (other, _) = await factory.CreateUserAsync();
        var given = await CreateAsync(ion, "Dat Mariei", mariaUser.Id);
        Assert.Equal(HttpStatusCode.OK, (await maria.PostApiAsync($"/api/tasks/{given.Id}/complete", new CompleteTaskRequest())).StatusCode);
        await factory.SetCompletedAtAsync(given.Id, DateTime.UtcNow.AddDays(-(TasksController.RecentDays + 2)));

        Assert.Contains(given.Id, (await ion.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!.Tasks.Select(t => t.Id));
        Assert.Contains(given.Id, (await maria.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!.Tasks.Select(t => t.Id));
        Assert.Empty((await other.GetApiAsync<TaskArchivePage>("/api/tasks/archive"))!.Tasks);
    }
}
