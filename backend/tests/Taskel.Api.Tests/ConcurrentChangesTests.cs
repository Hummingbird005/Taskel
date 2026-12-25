using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Controllers;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>What happens when several people, or one person twice, change the same thing at the same moment.</summary>
[Collection(ApiCollection.Name)]
public class ConcurrentChangesTests(TaskelApiFactory factory)
{
    private static readonly DateOnly Day = Absences.Today().AddDays(20);

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadApiAsync<T>())!;
    }

    private static Task<TaskResponse> CreateAsync(HttpClient client, string title, Guid? assigneeId = null, Guid? groupId = null, int? level = null) =>
        OkAsync<TaskResponse>(client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, Day, AssigneeId: assigneeId, GroupId: groupId, PriorityLevel: level)));

    private static UpdateTaskRequest Edit(TaskResponse from, string title) =>
        new(title, from.Description, from.IsCompleted, from.DueDate, from.Priority, from.Tags, from.StartDate, from.PriorityLevel, from.Version);

    private static async Task ChangedMeanwhileAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ChangedMeanwhileFilter.ProblemType, (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Type);
    }

    private static async Task<List<HttpStatusCode>> AtOnceAsync(IEnumerable<Func<Task<HttpResponseMessage>>> requests) =>
        [.. (await Task.WhenAll(requests.Select(r => Task.Run(r)))).Select(r => r.StatusCode)];

    [Fact]
    public async Task An_Edit_Of_An_Old_Copy_Does_Not_Reopen_A_Completed_Task()
    {
        var (manager, _) = await factory.CreateUserAsync();
        var (ana, anaUser) = await factory.CreateUserAsync();
        var old = await CreateAsync(manager, "Ofertă", anaUser.Id);
        await OkAsync<TaskResponse>(ana.PostApiAsync($"/api/tasks/{old.Id}/complete", new { }));

        await ChangedMeanwhileAsync(await manager.PutApiAsync($"/api/tasks/{old.Id}", Edit(old, "Ofertă nouă")));

        var now = (await manager.GetApiAsync<TaskResponse>($"/api/tasks/{old.Id}"))!;
        Assert.True(now.IsCompleted);
        Assert.Equal("Ofertă", now.Title);
        // On the task as it is now, the same edit goes through, and gives the version for the next one.
        var edited = await OkAsync<TaskResponse>(manager.PutApiAsync($"/api/tasks/{old.Id}", Edit(now, "Ofertă nouă")));
        Assert.True(edited.IsCompleted);
        Assert.NotEqual(now.Version, edited.Version);
        await OkAsync<TaskResponse>(manager.PutApiAsync($"/api/tasks/{old.Id}", Edit(edited, "Ofertă finală")));
    }

    [Fact]
    public async Task Of_Several_Edits_Of_The_Same_Copy_One_Is_Saved()
    {
        var (ana, _) = await factory.CreateUserAsync();
        var task = await CreateAsync(ana, "Raport");
        var statuses = await AtOnceAsync(Enumerable.Range(0, 6)
            .Select(i => (Func<Task<HttpResponseMessage>>)(() => ana.PutApiAsync($"/api/tasks/{task.Id}", Edit(task, $"Raport {i}")))));
        Assert.Single(statuses, HttpStatusCode.OK);
        Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task What_The_Reader_Does_Not_Edit_Does_Not_Make_The_Copy_Old()
    {
        var (ana, _) = await factory.CreateUserAsync();
        var task = await CreateAsync(ana, "Raport");
        (await ana.PostApiAsync($"/api/tasks/{task.Id}/messages", new { text = "O notă" })).EnsureSuccessStatusCode();
        (await ana.PutAsync($"/api/tasks/{task.Id}/read", null)).EnsureSuccessStatusCode();
        await OkAsync<TaskResponse>(ana.PutApiAsync($"/api/tasks/{task.Id}", Edit(task, "Raport nou")));
    }

    [Fact]
    public async Task One_Member_Of_The_Group_Takes_The_Task()
    {
        var (admin, adminUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(adminUser.Id, UserRole.Admin, null);
        var members = new List<(HttpClient Client, UserResponse User)>();
        for (var i = 0; i < 5; i++) members.Add(await factory.CreateUserAsync());
        var group = await OkAsync<GroupDetail>(admin.PostApiAsync("/api/admin/groups",
            new SaveGroupRequest($"G {Guid.NewGuid():N}"[..20], [.. members.Select(m => m.User.Id)])));

        for (var round = 0; round < 4; round++)
        {
            var task = await CreateAsync(admin, "Pentru grup", groupId: group.Id);
            var answers = await Task.WhenAll(members.Select(m => Task.Run(() => m.Client.PostAsync($"/api/tasks/{task.Id}/claim", null))));
            var winner = Assert.Single(answers.Index(), a => a.Item.StatusCode == HttpStatusCode.OK).Index;
            var now = (await admin.GetApiAsync<TaskResponse>($"/api/tasks/{task.Id}"))!;
            Assert.Equal(members[winner].User.Id, now.Assignee!.Id);
        }
    }

    [Fact]
    public async Task Completing_Twice_At_Once_Sends_One_Email()
    {
        var (ana, _) = await factory.CreateUserAsync();
        var customer = $"client-{Guid.NewGuid():N}@example.com";
        factory.Emails.DelayRepliesTo(customer, TimeSpan.FromMilliseconds(150));
        var task = await OkAsync<TaskResponse>(ana.PostApiAsync("/api/tasks/from-email",
            new { subject = "Cerere", sender = customer, senderEmail = customer, body = "Bună" }));

        var statuses = await AtOnceAsync(Enumerable.Repeat(
            () => ana.PostApiAsync($"/api/tasks/{task.Id}/complete", new { response = "Gata." }), 5));

        Assert.Single(statuses, HttpStatusCode.OK);
        Assert.Equal(4, statuses.Count(s => s == HttpStatusCode.Conflict));
        Assert.Single(factory.Emails.SentTo(customer));
    }

    [Fact]
    public async Task A_Move_While_The_Email_Is_Sent_Waits_For_It()
    {
        var (ana, anaUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, $"D {Guid.NewGuid():N}"[..20]);
        var customer = $"client-{Guid.NewGuid():N}@example.com";
        factory.Emails.DelayRepliesTo(customer, TimeSpan.FromMilliseconds(700));
        var task = await OkAsync<TaskResponse>(ana.PostApiAsync("/api/tasks/from-email",
            new { subject = "Cerere", sender = customer, senderEmail = customer, body = "Bună" }));

        var completing = ana.PostApiAsync($"/api/tasks/{task.Id}/complete", new { response = "Gata." });
        await Task.Delay(250);
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, $"E {Guid.NewGuid():N}"[..20]);

        Assert.Equal(HttpStatusCode.OK, (await completing).StatusCode);
        Assert.Single(factory.Emails.SentTo(customer));
        Assert.True(await factory.InDbAsync(db => db.Tasks.AnyAsync(t => t.Id == task.Id && t.IsCompleted && t.ReassignFromId == null)));
    }

    [Fact]
    public async Task Answers_Given_At_Once_Take_The_Distributed_Task_Off_Hold()
    {
        var (boss, _) = await factory.CreateUserAsync();
        var people = new List<(HttpClient Client, UserResponse User)>();
        for (var i = 0; i < 4; i++) people.Add(await factory.CreateUserAsync());
        var task = await CreateAsync(boss, "De distribuit");
        var given = await OkAsync<TaskResponse>(boss.PostApiAsync($"/api/tasks/{task.Id}/distribute",
            new { recipients = people.Select(p => p.User.Id.ToString()) }));
        Assert.Equal(TaskState.Waiting, given.State);

        var statuses = await AtOnceAsync(people.Select(p => (Func<Task<HttpResponseMessage>>)(() =>
            p.Client.PostApiAsync($"/api/tasks/{given.Distributions!.Single(d => d.Assignee!.Id == p.User.Id).TaskId}/complete",
                new { response = "Răspuns" }))));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s));
        Assert.Equal(TaskState.Open, (await boss.GetApiAsync<TaskResponse>($"/api/tasks/{task.Id}"))!.State);
    }

    [Fact]
    public async Task Tasks_Created_At_Once_Get_Different_Levels()
    {
        var (boss, _) = await factory.CreateUserAsync();
        var (_, ana) = await factory.CreateUserAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => CreateAsync(boss, $"T{i}", ana.Id, level: 1))));
        var levels = await factory.InDbAsync(db => db.Tasks.Where(t => t.AssigneeId == ana.Id).Select(t => t.PriorityLevel!.Value).ToListAsync());
        Assert.Equal(Enumerable.Range(1, 8), levels.Order());
    }

#pragma warning disable EF1002 // The name is made of a Guid.
    /// <summary>Makes the database refuse this person's revocations: the last step of a move, after the others.</summary>
    private async Task<IAsyncDisposable> BreakMovesOfAsync(Guid userId)
    {
        var name = $"break_{userId:N}";
        await factory.InDbAsync(db => db.Database.ExecuteSqlRawAsync($"""
            CREATE FUNCTION {name}() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''broken''; END';
            CREATE TRIGGER {name} BEFORE INSERT ON task_revocations FOR EACH ROW WHEN (NEW."UserId" = '{userId}') EXECUTE FUNCTION {name}();
            """));
        return new Repair(factory, name);
    }

    private sealed class Repair(TaskelApiFactory factory, string name) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() =>
            await factory.InDbAsync(db => db.Database.ExecuteSqlRawAsync($"DROP FUNCTION {name}() CASCADE"));
    }
#pragma warning restore EF1002

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Move_Or_Departure_Cut_Short_Changes_Nothing(bool leaves)
    {
        var (admin, adminUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(adminUser.Id, UserRole.Admin, null);
        var (ana, anaUser) = await factory.CreateUserAsync();
        var from = $"D {Guid.NewGuid():N}"[..20];
        await factory.SetRoleAsync(anaUser.Id, UserRole.User, from);
        var task = await CreateAsync(ana, "Al Anei");

        Task<HttpResponseMessage> MoveAsync() => leaves
            ? admin.PostAsync($"/api/admin/users/{anaUser.Id}/leave", null)
            : admin.PutApiAsync($"/api/admin/users/{anaUser.Id}", new UpdateUserRequest(UserRole.User, "Alt departament"));

        await using (await BreakMovesOfAsync(anaUser.Id))
        {
            HttpStatusCode? status = null;
            // The test server hands over an error nobody handled as an exception.
            try { status = (await MoveAsync()).StatusCode; }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException) { }
            Assert.True(status is null or HttpStatusCode.InternalServerError, status.ToString());
        }

        var user = await factory.InDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == anaUser.Id));
        Assert.Equal(from, user.Department);
        Assert.Null(user.LeftAt);
        Assert.Null(await factory.InDbAsync(db => db.Tasks.Where(t => t.Id == task.Id).Select(t => t.ReassignFromId).SingleAsync()));
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/tasks/{task.Id}")).StatusCode);

        // Done again, it goes through whole.
        (await MoveAsync()).EnsureSuccessStatusCode();
        Assert.Equal(anaUser.Id, await factory.InDbAsync(db => db.Tasks.Where(t => t.Id == task.Id).Select(t => t.ReassignFromId).SingleAsync()));
    }
}
