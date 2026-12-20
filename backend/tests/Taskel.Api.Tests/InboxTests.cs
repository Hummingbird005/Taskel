using System.Net;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>
/// The inbox: each task's last activity, and whether someone else did something on it since the reader last opened it.
/// </summary>
[Collection(ApiCollection.Name)]
public class InboxTests(TaskelApiFactory factory)
{
    private static async Task<TaskResponse> CreateAsync(HttpClient client, string title, Guid? assigneeId = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: assigneeId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task<InboxStateResponse> StateAsync(HttpClient client, Guid id) =>
        (await client.GetApiAsync<TaskResponse>($"/api/tasks/{id}"))!.Inbox!;

    private static async Task<InboxStateResponse> ListedStateAsync(HttpClient client, Guid id) =>
        (await client.GetApiAsync<List<TaskResponse>>("/api/tasks"))!.Single(t => t.Id == id).Inbox!;

    [Fact]
    public async Task A_Task_Given_By_Someone_Else_Is_Unread_Until_Opened()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var (andrei, andreiUser) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "Ofertă client", andreiUser.Id);

        var state = await ListedStateAsync(andrei, task.Id);
        Assert.True(state.Unread);
        Assert.Null(state.ReadAt);
        Assert.Equal(InboxActivityKind.Created, state.Latest!.Kind);

        Assert.Equal(HttpStatusCode.NoContent, (await andrei.PutAsync($"/api/tasks/{task.Id}/read", null)).StatusCode);
        state = await ListedStateAsync(andrei, task.Id);
        Assert.False(state.Unread);
        Assert.NotNull(state.ReadAt);

        // The creator's own task never shows as unread to them.
        Assert.False((await StateAsync(maria, task.Id)).Unread);
    }

    [Fact]
    public async Task Someone_Elses_Message_Makes_It_Unread_Again_But_Your_Own_Does_Not()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var (andrei, andreiUser) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "Raport", andreiUser.Id);
        await andrei.PutAsync($"/api/tasks/{task.Id}/read", null);
        await maria.PutAsync($"/api/tasks/{task.Id}/read", null);

        var posted = await andrei.PostApiAsync($"/api/tasks/{task.Id}/messages", new PostMessageRequest("Am început lucrul."));
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);

        Assert.False((await StateAsync(andrei, task.Id)).Unread);
        var state = await StateAsync(maria, task.Id);
        Assert.True(state.Unread);
        Assert.Equal(InboxActivityKind.Message, state.Latest!.Kind);
        Assert.Equal(TaskMessageKind.Note, state.Latest.MessageKind);
        Assert.Equal("Am început lucrul.", state.Latest.Text);
        Assert.Equal(andreiUser.Id, state.Latest.Author!.Id);
        Assert.Equal(state.Latest.At, state.LastActivityAt);
    }

    [Fact]
    public async Task Completing_Shows_The_Answer_To_The_Creator()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var (andrei, andreiUser) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "Verifică stocul", andreiUser.Id);
        await maria.PutAsync($"/api/tasks/{task.Id}/read", null);

        Assert.Equal(HttpStatusCode.OK,
            (await andrei.PostApiAsync($"/api/tasks/{task.Id}/complete", new { response = "Stoc suficient." })).StatusCode);

        var state = await StateAsync(maria, task.Id);
        Assert.True(state.Unread);
        Assert.Equal(InboxActivityKind.Completed, state.Latest!.Kind);
        Assert.Equal("Stoc suficient.", state.Latest.Text);
    }

    [Fact]
    public async Task Marking_Unread_Holds_Until_Opened_Again()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "Al meu");
        Assert.False((await StateAsync(maria, task.Id)).Unread);

        Assert.Equal(HttpStatusCode.NoContent, (await maria.DeleteAsync($"/api/tasks/{task.Id}/read")).StatusCode);
        Assert.True((await StateAsync(maria, task.Id)).Unread);
        Assert.True((await ListedStateAsync(maria, task.Id)).Unread);

        await maria.PutAsync($"/api/tasks/{task.Id}/read", null);
        Assert.False((await StateAsync(maria, task.Id)).Unread);
    }

    [Fact]
    public async Task Only_Those_Who_Reach_The_Task_Can_Mark_It()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var (stranger, _) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "Privat");

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsync($"/api/tasks/{task.Id}/read", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"/api/tasks/{task.Id}/read")).StatusCode);
    }

    [Fact]
    public async Task Opening_The_Same_Task_Twice_At_Once_Works()
    {
        var (maria, _) = await factory.CreateUserAsync();
        var task = await CreateAsync(maria, "De două ori");
        var both = await Task.WhenAll(
            maria.PutAsync($"/api/tasks/{task.Id}/read", null), maria.PutAsync($"/api/tasks/{task.Id}/read", null));
        Assert.All(both, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
    }
}
