using System.Net;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>A manager takes open tasks from someone in the department and gives them to a colleague, on leave or not.</summary>
[Collection(ApiCollection.Name)]
public class ReassignHeldTests(TaskelApiFactory factory)
{
    private const string Url = "/api/team/tasks/reassign";

    private readonly string department = $"Dept {Guid.NewGuid():N}"[..20];

    private record Person(HttpClient Client, UserResponse User)
    {
        public Guid Id => User.Id;
    }

    private async Task<Person> PersonAsync(UserRole role = UserRole.User, string? elsewhere = null)
    {
        var (client, user) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(user.Id, role, elsewhere ?? department);
        return new(client, user);
    }

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await call;
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadApiAsync<T>())!;
    }

    private static Task<TaskResponse> TaskAsync(Person creator, string title, Person? assignee = null, Guid? projectId = null,
        int? level = null, DateOnly? due = null) =>
        OkAsync<TaskResponse>(creator.Client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, DueDate: due, AssigneeId: assignee?.Id, ProjectId: projectId, PriorityLevel: level)),
            HttpStatusCode.Created);

    private static Task<HttpResponseMessage> MoveAsync(Person by, Person to, string? note, params Guid[] ids) =>
        by.Client.PostApiAsync(Url, new ReassignHeldRequest(ids, to.Id, note));

    private static async Task<TaskResponse> SeenAsync(Person person, Guid id) => (await person.Client.GetApiAsync<TaskResponse>($"/api/tasks/{id}"))!;

    private async Task<IReadOnlyList<EmailMessage>> WaitForAsync(Person person, int count)
    {
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(person.User.Email).Count < count; i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(person.User.Email);
    }

    [Fact]
    public async Task A_Manager_Moves_Someones_Tasks_To_A_Colleague()
    {
        var (boss, ana, dan, giver) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync(), await PersonAsync(elsewhere: "Altul"));
        var own = await TaskAsync(ana, "Al Anei");
        var given = await TaskAsync(giver, "Dat Anei", ana);
        var mailsBefore = (await WaitForAsync(ana, 1)).Count;
        await OkAsync<TaskResponse>(ana.Client.PostApiAsync($"/api/tasks/{given.Id}/wait", new { reason = "Aștept oferta" }));

        var moved = await OkAsync<List<TaskResponse>>(MoveAsync(boss, dan, "E urgent", own.Id, given.Id));
        Assert.All(moved, t => Assert.Equal(dan.Id, t.Assignee!.Id));

        // The creators stay: Ana reads hers as its creator, and no longer sees the other.
        var hers = await SeenAsync(ana, own.Id);
        Assert.Equal((TaskAccess.Creator, ana.Id, dan.Id), (hers.Access, hers.CreatedBy.Id, hers.Assignee!.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await ana.Client.GetAsync($"/api/tasks/{given.Id}")).StatusCode);
        var dans = await SeenAsync(dan, given.Id);
        Assert.Equal((TaskAccess.Assignee, giver.Id), (dans.Access, dans.CreatedBy.Id));
        Assert.Equal((ana.Id, TakeoverKind.ByManager), (dans.TakenOver!.From.Id, dans.TakenOver.How));
        Assert.Null(dans.WaitingReason);
        Assert.True(dans.Inbox!.Unread);

        var step = Assert.Single((await giver.Client.GetApiAsync<List<TaskMessageResponse>>($"/api/tasks/{given.Id}/conversation"))!);
        Assert.Equal((TaskMessageKind.Reassigned, boss.Id), (step.Kind, step.Author!.Id));
        Assert.Equal($"De la {ana.User.DisplayName} la {dan.User.DisplayName}\nMesaj: E urgent", step.Text);

        // One email each, with both tasks and the message.
        var toDan = Assert.Single(await WaitForAsync(dan, 1));
        var toAna = (await WaitForAsync(ana, mailsBefore + 1))[^1];
        Assert.Contains("ți-a dat 2 task-uri care erau la un coleg", toDan.Body);
        Assert.Contains("a dat altcuiva 2 task-uri la care lucrai", toAna.Body);
        Assert.Contains($"Dat Anei (acum la {dan.User.DisplayName})", toAna.Body);
        foreach (var mail in new[] { toDan, toAna })
        {
            Assert.Contains("Al Anei", mail.Body);
            Assert.Contains("E urgent", mail.Body);
        }

        var entry = await factory.InDbAsync(db => db.AuditEntries.AsNoTracking().SingleAsync(e => e.TargetId == dan.Id && e.Action == AuditActions.TasksReassigned));
        Assert.Equal(boss.Id, entry.ActorId);
    }

    [Fact]
    public async Task One_Task_Is_Announced_With_Its_Details_And_Can_Go_Back_To_Its_Creator()
    {
        var (boss, ana, dan) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync());
        var task = await TaskAsync(dan, "Raport", ana);
        var back = Assert.Single(await OkAsync<List<TaskResponse>>(MoveAsync(boss, dan, null, task.Id)));
        Assert.Null(back.Assignee);
        Assert.Equal(TaskAccess.Creator, (await SeenAsync(dan, task.Id)).Access);
        var mail = Assert.Single(await WaitForAsync(dan, 1));
        Assert.Equal("Task realocat ție: Raport", mail.Subject);
        Assert.DoesNotContain("s-a mutat", mail.Body);
        // Not hers in any way now: nothing about Delegate.
        Assert.DoesNotContain("Delegate", (await WaitForAsync(ana, 2))[^1].Body);
    }

    [Fact]
    public async Task Only_Within_The_Managers_Department()
    {
        var (boss, ana, dan) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync());
        var (otherBoss, outsider, admin) = (await PersonAsync(UserRole.Manager, "Altul"), await PersonAsync(elsewhere: "Altul"), await PersonAsync(UserRole.Admin, "IT"));
        var task = await TaskAsync(ana, "Al Anei");
        var foreign = await TaskAsync(outsider, "Din alt departament");

        Assert.Equal(HttpStatusCode.Forbidden, (await MoveAsync(dan, dan, null, task.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await MoveAsync(otherBoss, outsider, null, task.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(boss, outsider, null, task.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(boss, ana, null, task.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await MoveAsync(boss, dan, null, task.Id, Guid.NewGuid())).StatusCode);
        // All or nothing.
        Assert.Equal(HttpStatusCode.Forbidden, (await MoveAsync(boss, dan, null, task.Id, foreign.Id)).StatusCode);
        Assert.Null((await SeenAsync(ana, task.Id)).Assignee);

        await OkAsync<List<TaskResponse>>(MoveAsync(admin, outsider, null, task.Id));
        Assert.Equal(outsider.Id, (await SeenAsync(ana, task.Id)).Assignee!.Id);
    }

    [Fact]
    public async Task Tasks_Nobody_Holds_Wait_For_Answers_Or_Belong_To_Another_Project_Stay()
    {
        var (boss, ana, dan) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync());
        var done = await TaskAsync(ana, "Gata");
        await OkAsync<TaskResponse>(ana.Client.PutApiAsync($"/api/tasks/{done.Id}", new UpdateTaskRequest(done.Title, null, true)));
        Assert.Equal(HttpStatusCode.Conflict, (await MoveAsync(boss, dan, null, done.Id)).StatusCode);

        var project = await OkAsync<ProjectDetail>(boss.Client.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Proiect {Guid.NewGuid():N}"[..24], null, null, null, null, [ana.Id], [])), HttpStatusCode.Created);
        var inProject = await TaskAsync(ana, "Din proiect", projectId: project.Id);
        var refused = await MoveAsync(boss, dan, null, inProject.Id);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("OutsideProject", await refused.Content.ReadAsStringAsync());

        var shared = await TaskAsync(ana, "Distribuit");
        var distributed = await ana.Client.PostApiAsync($"/api/tasks/{shared.Id}/distribute", new { recipients = new[] { boss.Id.ToString() } });
        Assert.True(distributed.IsSuccessStatusCode, await distributed.Content.ReadAsStringAsync());
        refused = await MoveAsync(boss, dan, null, shared.Id);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("WaitingForAnswers", await refused.Content.ReadAsStringAsync());

        // A copy cannot go to the one waiting for its answer.
        var copy = await factory.InDbAsync(db => db.Tasks.Where(t => t.ParentTaskId == shared.Id).Select(t => t.Id).SingleAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(boss, ana, null, copy)).StatusCode);
        Assert.Equal(dan.Id, Assert.Single(await OkAsync<List<TaskResponse>>(MoveAsync(boss, dan, null, copy))).Assignee!.Id);
    }

    [Fact]
    public async Task To_Someone_On_Leave_They_Reach_The_Substitute()
    {
        var (boss, ana, dan, maria) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync(), await PersonAsync());
        var (first, second) = (await TaskAsync(ana, "Unu"), await TaskAsync(ana, "Doi"));
        var today = Absences.Today();
        await OkAsync<AbsenceResponse>(dan.Client.PutApiAsync("/api/absence", new SaveAbsenceRequest(today, today.AddDays(3), maria.Id)));
        var moved = await OkAsync<List<TaskResponse>>(MoveAsync(boss, dan, null, first.Id, second.Id));
        Assert.All(moved, t => Assert.Equal((maria.Id, true), (t.Assignee!.Id, t.Forwards[^1].OnLeave)));
        Assert.Contains($"{dan.User.DisplayName} e în concediu", (await WaitForAsync(maria, 2))[^1].Body);
        // Maria already has them: giving them to Dan again would bring them straight back.
        Assert.Equal(HttpStatusCode.BadRequest, (await MoveAsync(boss, dan, null, first.Id)).StatusCode);
    }

    [Fact]
    public async Task Levels_Stay_Unique_On_The_New_Persons_Day()
    {
        var (boss, ana, dan, maria) = (await PersonAsync(UserRole.Manager), await PersonAsync(), await PersonAsync(), await PersonAsync());
        var day = Absences.Today().AddDays(4);
        var ids = new List<Guid>();
        foreach (var person in new[] { ana, dan })
        {
            for (var level = 1; level <= 2; level++) ids.Add((await TaskAsync(person, $"Nivel {level}", level: level, due: day)).Id);
        }
        var marias = await TaskAsync(maria, "Al Mariei", level: 1, due: day);
        await OkAsync<List<TaskResponse>>(MoveAsync(boss, maria, null, [.. ids]));
        ids.Add(marias.Id);
        var levels = await factory.InDbAsync(db => db.Tasks.Where(t => ids.Contains(t.Id)).Select(t => t.PriorityLevel).ToListAsync());
        Assert.Equal([1, 2, 3, 4, 5], levels.Select(l => l!.Value).Order());
    }
}
