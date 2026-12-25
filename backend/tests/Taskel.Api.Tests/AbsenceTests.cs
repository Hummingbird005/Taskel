using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>Leave: setting it, and the tasks given to someone away reaching their substitute.</summary>
[Collection(ApiCollection.Name)]
public class AbsenceTests(TaskelApiFactory factory)
{
    private const string Absence = "/api/absence";
    private static DateOnly Today => Absences.Today();

    private record Person(HttpClient Client, UserResponse User)
    {
        public Guid Id => User.Id;
    }

    private async Task<Person> PersonAsync(UserRole role = UserRole.User, string? department = null)
    {
        var (client, user) = await factory.CreateUserAsync();
        if (role != UserRole.User || department is not null) await factory.SetRoleAsync(user.Id, role, department);
        return new(client, user);
    }

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await call;
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadApiAsync<T>())!;
    }

    private static Task<AbsenceResponse> LeaveAsync(Person person, Person? substitute, int from = 0, int until = 7) =>
        OkAsync<AbsenceResponse>(person.Client.PutApiAsync(Absence,
            new SaveAbsenceRequest(Today.AddDays(from), Today.AddDays(until), substitute?.Id)));

    private static Task<TaskResponse> GiveAsync(Person giver, Person to, string title = "Ofertă", Guid? projectId = null, int? level = null, DateOnly? due = null) =>
        OkAsync<TaskResponse>(giver.Client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, DueDate: due, AssigneeId: to.Id, ProjectId: projectId, PriorityLevel: level)), HttpStatusCode.Created);

    private static async Task<TaskResponse> SeenAsync(Person person, Guid id) => (await person.Client.GetApiAsync<TaskResponse>($"/api/tasks/{id}"))!;

    private static async Task<UserAbsenceResponse> AskAsync(Person giver, Person about, Guid? projectId = null) =>
        (await giver.Client.GetApiAsync<UserAbsenceResponse>($"/api/users/{about.Id}/absence{(projectId is null ? "" : $"?projectId={projectId}")}"))!;

    private async Task<IReadOnlyList<EmailMessage>> WaitForAsync(string address, int count)
    {
        for (var i = 0; i < 100 && factory.Emails.NotificationsTo(address).Count < count; i++) await Task.Delay(30);
        return factory.Emails.NotificationsTo(address);
    }

    private static async Task<ProjectDetail> ProjectAsync(Person lead, params Guid[] members) =>
        await OkAsync<ProjectDetail>(lead.Client.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Proiect {Guid.NewGuid():N}"[..24], null, null, null, null, [.. members], [])), HttpStatusCode.Created);

    /// <summary>The task is with the substitute, and its last step says why.</summary>
    private static void AssertRedirected(TaskResponse task, Person away, Person substitute)
    {
        Assert.Equal(substitute.Id, task.Assignee?.Id);
        var step = task.Forwards[^1];
        Assert.True(step.OnLeave);
        Assert.False(step.ReturnPending);
        Assert.Equal((away.Id, substitute.Id), (step.From.Id, step.ToUser!.Id));
    }

    // ---------- setting it ----------

    [Fact]
    public async Task A_Leave_Is_Set_Changed_And_Ended_By_The_Person()
    {
        var (ana, maria) = (await PersonAsync(), await PersonAsync());
        var none = (await ana.Client.GetApiAsync<AbsenceResponse>(Absence))!;
        Assert.Equal((null, null, false, null), (none.From, none.Until, none.Active, none.Substitute));

        var coming = await LeaveAsync(ana, maria, 3, 10);
        Assert.False(coming.Active);
        Assert.Equal(maria.Id, coming.Substitute!.Id);
        // Until it starts, nothing changes for whoever gives them a task.
        Assert.Null((await AskAsync(maria, ana)).Until);

        Assert.True((await LeaveAsync(ana, maria, 0, 10)).Active);
        var replacing = Assert.Single((await maria.Client.GetApiAsync<AbsenceResponse>(Absence))!.Replacing);
        Assert.Equal((ana.Id, Today, Today.AddDays(10)), (replacing.User.Id, replacing.From, replacing.Until));
        Assert.Equal(Today.AddDays(10), replacing.User.AwayUntil);

        var ended = await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync(Absence));
        Assert.Null(ended.From);
        Assert.Empty((await maria.Client.GetApiAsync<AbsenceResponse>(Absence))!.Replacing);
    }

    [Fact]
    public async Task Impossible_Leaves_Are_Refused()
    {
        var ana = await PersonAsync();
        async Task RefusedAsync(DateOnly? from, DateOnly? until, Guid? substitute, string field)
        {
            var response = await ana.Client.PutApiAsync(Absence, new SaveAbsenceRequest(from, until, substitute));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains($"\"{field}\"", await response.Content.ReadAsStringAsync());
        }
        await RefusedAsync(null, Today, null, "From");
        await RefusedAsync(Today, Today.AddDays(-1), null, "Until");
        await RefusedAsync(Today.AddDays(-5), Today.AddDays(-1), null, "Until");
        await RefusedAsync(Today, Today.AddDays(Absences.MaxDays), null, "Until");
        await RefusedAsync(Today.AddDays(400), Today.AddDays(401), null, "From");
        await RefusedAsync(Today, Today, ana.Id, "SubstituteId");
        await RefusedAsync(Today, Today, Guid.NewGuid(), "SubstituteId");
        Assert.Null((await ana.Client.GetApiAsync<AbsenceResponse>(Absence))!.From);
    }

    [Fact]
    public async Task The_Substitute_Is_Told_When_Chosen_And_When_The_Period_Changes()
    {
        var (ana, maria) = (await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria, 1, 5);
        // The same again is not news.
        await LeaveAsync(ana, maria, 1, 5);
        await LeaveAsync(ana, maria, 1, 6);
        var mails = await WaitForAsync(maria.User.Email, 2);
        Assert.Equal(2, mails.Count);
        Assert.StartsWith($"Înlocuitor pentru {ana.User.DisplayName}", mails[0].Subject);
        Assert.Contains($"de pe {AbsenceNotifier.Day(Today.AddDays(1))} până pe {AbsenceNotifier.Day(Today.AddDays(5))}", mails[0].Body);
        Assert.Contains("/?view=absence", mails[0].Body);
    }

    [Fact]
    public async Task The_Leave_Of_The_Substitute_Is_Shown_When_The_Two_Overlap()
    {
        var (ana, maria) = (await PersonAsync(), await PersonAsync());
        await LeaveAsync(maria, null, 5, 9);
        Assert.Equal(new AbsencePeriod(Today.AddDays(5), Today.AddDays(9)), (await LeaveAsync(ana, maria, 0, 5)).SubstituteAway);
        Assert.Null((await LeaveAsync(ana, maria, 0, 4)).SubstituteAway);
    }

    // ---------- a task given to someone away ----------

    [Fact]
    public async Task A_New_Task_Goes_To_The_Substitute_And_The_Person_Away_Can_Read_It()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var before = await GiveAsync(dan, ana, "Dinainte");
        await LeaveAsync(ana, maria);
        var ask = await AskAsync(dan, ana);
        Assert.Equal((Today.AddDays(7), (Guid?)maria.Id, null), (ask.Until, ask.GoesTo?.Id, ask.Kept));

        var task = await GiveAsync(dan, ana);
        AssertRedirected(task, ana, maria);
        Assert.Equal(TaskAccess.Assignee, (await SeenAsync(maria, task.Id)).Access);
        var anas = await SeenAsync(ana, task.Id);
        Assert.Equal(TaskAccess.Viewer, anas.Access);
        // What she already had stays with her, and is shown as away.
        var kept = await SeenAsync(dan, before.Id);
        Assert.Equal((ana.Id, Today.AddDays(7)), (kept.Assignee!.Id, kept.Assignee.AwayUntil!.Value));

        // News to both of them, not to whoever gave it.
        Assert.True((await SeenAsync(maria, task.Id)).Inbox!.Unread);
        Assert.True(anas.Inbox!.Unread);
        Assert.Equal(InboxActivityKind.OnLeave, anas.Inbox.Latest!.Kind);
        Assert.False((await SeenAsync(dan, task.Id)).Inbox!.Unread);

        // Back early: the task stays with Maria, the next one is Ana's again.
        await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync(Absence));
        Assert.Equal(maria.Id, (await SeenAsync(dan, task.Id)).Assignee!.Id);
        Assert.Equal(ana.Id, (await GiveAsync(dan, ana)).Assignee!.Id);
    }

    [Fact]
    public async Task The_Email_Goes_To_The_Substitute_And_Says_Why()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria);
        await WaitForAsync(maria.User.Email, 1);
        await GiveAsync(dan, ana, "Raport");
        var mail = (await WaitForAsync(maria.User.Email, 2))[1];
        Assert.Equal("Task nou: Raport", mail.Subject);
        Assert.Contains($"pentru că {ana.User.DisplayName} e în concediu până pe {AbsenceNotifier.Day(Today.AddDays(7))}", mail.Body);
        Assert.Empty(factory.Emails.NotificationsTo(ana.User.Email));
    }

    [Fact]
    public async Task It_Stays_With_The_Person_When_The_Substitute_Cannot_Get_It()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        async Task StaysAsync(Person giver, AbsenceKept why)
        {
            Assert.Equal((null, (AbsenceKept?)why), ((await AskAsync(giver, ana)).GoesTo, (await AskAsync(giver, ana)).Kept));
            var task = await GiveAsync(giver, ana);
            Assert.Equal(ana.Id, task.Assignee!.Id);
            Assert.Empty(task.Forwards);
        }
        await LeaveAsync(ana, null);
        await StaysAsync(dan, AbsenceKept.NoSubstitute);
        await LeaveAsync(ana, maria);
        await StaysAsync(maria, AbsenceKept.YouAreSubstitute);
        // One step only: Maria's own substitute does not get Ana's tasks.
        await LeaveAsync(maria, dan);
        await StaysAsync(await PersonAsync(), AbsenceKept.SubstituteAway);
        await OkAsync<AbsenceResponse>(maria.Client.DeleteAsync(Absence));
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == maria.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LeftAt, DateTime.UtcNow)));
        await StaysAsync(dan, AbsenceKept.NoSubstitute);
    }

    [Fact]
    public async Task A_Project_Task_Goes_Only_To_A_Substitute_In_The_Project()
    {
        var (lead, ana, maria, dan) = (await PersonAsync(UserRole.Manager, "Vânzări"), await PersonAsync(), await PersonAsync(), await PersonAsync());
        var without = await ProjectAsync(lead, ana.Id);
        var with = await ProjectAsync(lead, ana.Id, maria.Id, dan.Id);
        await LeaveAsync(ana, maria);
        Assert.Equal(AbsenceKept.SubstituteOutsideProject, (await AskAsync(lead, ana, without.Id)).Kept);
        Assert.Equal(ana.Id, (await GiveAsync(lead, ana, projectId: without.Id)).Assignee!.Id);
        Assert.Equal(maria.Id, (await AskAsync(lead, ana, with.Id)).GoesTo!.Id);
        AssertRedirected(await GiveAsync(lead, ana, projectId: with.Id), ana, maria);

        // Put in someone's place in the project, she gets their tasks as they are given to her: Maria has them.
        var dans = await GiveAsync(lead, dan, projectId: with.Id);
        await OkAsync<ProjectDetail>(lead.Client.PostApiAsync($"/api/projects/{with.Id}/replace", new ReplaceMemberRequest(dan.Id, ana.Id, null)));
        AssertRedirected(await SeenAsync(lead, dans.Id), ana, maria);
    }

    [Fact]
    public async Task Assigning_Redirects_But_Saving_The_Same_Person_Again_Does_Not()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var old = await GiveAsync(dan, ana);
        var free = await GiveAsync(dan, maria);
        await LeaveAsync(ana, maria);
        Task<TaskResponse> AssignAsync(Guid id, Guid? to) =>
            OkAsync<TaskResponse>(dan.Client.PutApiAsync($"/api/tasks/{id}/assignee", new AssignTaskRequest(to, null)));

        var same = await AssignAsync(old.Id, ana.Id);
        Assert.Equal(ana.Id, same.Assignee!.Id);
        Assert.Empty(same.Forwards);
        // Maria already has it: nothing to record.
        Assert.Empty((await AssignAsync(free.Id, ana.Id)).Forwards);
        await AssignAsync(free.Id, null);
        AssertRedirected(await AssignAsync(free.Id, ana.Id), ana, maria);
    }

    [Fact]
    public async Task A_Forwarded_Task_Reaches_The_Substitute_And_Comes_Back_From_Them()
    {
        var (dan, elena, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria);
        var task = await GiveAsync(dan, elena);
        await OkAsync<TaskResponse>(elena.Client.PostApiAsync($"/api/tasks/{task.Id}/forward", new { assigneeId = ana.Id, note = "Te rog", returnToMe = true }));
        var marias = await SeenAsync(maria, task.Id);
        AssertRedirected(marias, ana, maria);
        Assert.Equal([false, true], marias.Forwards.Select(f => f.OnLeave));
        Assert.Equal(elena.Id, marias.ReturnsTo!.Id);
        await OkAsync<TaskResponse>(maria.Client.PostApiAsync($"/api/tasks/{task.Id}/complete", new { response = "Gata" }));
        Assert.Equal(elena.Id, (await SeenAsync(elena, task.Id)).Assignee!.Id);
    }

    [Fact]
    public async Task What_Comes_Back_To_Someone_Away_Is_Theirs()
    {
        var (dan, ana, maria, elena) = (await PersonAsync(), await PersonAsync(), await PersonAsync(), await PersonAsync());
        var task = await GiveAsync(dan, ana);
        await OkAsync<TaskResponse>(ana.Client.PostApiAsync($"/api/tasks/{task.Id}/forward", new { assigneeId = elena.Id, returnToMe = true }));
        await LeaveAsync(ana, maria);
        await OkAsync<TaskResponse>(elena.Client.PostApiAsync($"/api/tasks/{task.Id}/complete", new { response = "Gata" }));
        Assert.Equal(ana.Id, (await SeenAsync(ana, task.Id)).Assignee!.Id);
    }

    [Fact]
    public async Task A_Forward_To_The_Creators_Substitute_Is_Theirs_As_The_Creator()
    {
        // Maria created it and replaces Ana: passed on to Ana by Elena, it comes back to Maria.
        var (maria, elena, ana) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria);
        var task = await GiveAsync(maria, elena);
        await OkAsync<TaskResponse>(elena.Client.PostApiAsync($"/api/tasks/{task.Id}/forward", new { assigneeId = ana.Id }));
        var seen = await SeenAsync(maria, task.Id);
        Assert.Null(seen.Assignee);
        Assert.Equal(TaskAccess.Creator, seen.Access);
        Assert.True(seen.Forwards[^1].OnLeave);
    }

    [Fact]
    public async Task Distributed_Copies_And_Emails_From_Outlook_Are_Redirected()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria);
        var own = await OkAsync<TaskResponse>(dan.Client.PostApiAsync("/api/tasks", new CreateTaskRequest("Sondaj", null)), HttpStatusCode.Created);
        var parent = await OkAsync<TaskResponse>(dan.Client.PostApiAsync($"/api/tasks/{own.Id}/distribute", new { recipients = new[] { ana.Id.ToString() } }));
        Assert.Contains(maria.User.DisplayName!, parent.WaitingReason);
        var copy = await SeenAsync(maria, Assert.Single(parent.Distributions!).TaskId);
        AssertRedirected(copy, ana, maria);
        await OkAsync<TaskResponse>(maria.Client.PostApiAsync($"/api/tasks/{copy.Id}/complete", new { response = "Da" }));
        Assert.Equal(TaskState.Open, (await SeenAsync(dan, own.Id)).State);

        var email = await OkAsync<DistributedEmailResponse>(dan.Client.PostApiAsync("/api/tasks/from-email/distribute", new
        {
            subject = "Cerere", senderEmail = "client@example.com", body = "Text", recipients = new[] { ana.Id.ToString() }
        }), HttpStatusCode.Created);
        AssertRedirected(await SeenAsync(dan, email.TaskIds[0]), ana, maria);

        // The macro's list says it before.
        var lines = await dan.Client.GetStringAsync("/api/outlook/recipients");
        Assert.Contains($"{ana.User.Email}\tîn concediu până pe {Today.AddDays(7):dd.MM.yyyy}, ajunge la {maria.User.DisplayName}\n", lines);
    }

    [Fact]
    public async Task Tasks_Given_By_A_Manager_From_The_Reassign_List_Are_Redirected()
    {
        var department = $"Dept {Guid.NewGuid():N}"[..20];
        var (boss, gone, ana, maria) = (await PersonAsync(UserRole.Manager, department), await PersonAsync(department: department),
            await PersonAsync(department: department), await PersonAsync(department: department));
        var given = await GiveAsync(boss, gone);
        var own = await OkAsync<TaskResponse>(gone.Client.PostApiAsync("/api/tasks", new CreateTaskRequest("Al lui", null)), HttpStatusCode.Created);
        await factory.InDbAsync(async db =>
        {
            (await db.Users.FirstAsync(u => u.Id == gone.Id)).Department = "Altul";
            await db.SaveChangesAsync();
            return 0;
        });
        await LeaveAsync(ana, maria);
        await OkAsync<List<TaskResponse>>(boss.Client.PostApiAsync("/api/team/reassign", new ReassignRequest([given.Id, own.Id], ana.Id, null)));
        AssertRedirected(await SeenAsync(maria, given.Id), ana, maria);
        // The leaver's own task becomes Ana's; Maria works on it and the answer goes to Ana.
        var owned = await SeenAsync(maria, own.Id);
        AssertRedirected(owned, ana, maria);
        Assert.Equal(ana.Id, owned.CreatedBy.Id);
    }

    [Fact]
    public async Task On_The_Substitutes_Full_Day_The_Task_Loses_Its_Level_Instead_Of_Being_Refused()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var day = Today.AddDays(2);
        await GiveAsync(dan, maria, "Ultimul nivel", level: PriorityLevels.Max, due: day);
        await LeaveAsync(ana, maria);
        var task = await GiveAsync(dan, ana, level: PriorityLevels.Max, due: day);
        AssertRedirected(task, ana, maria);
        Assert.Null(task.PriorityLevel);
    }

    [Fact]
    public async Task Tasks_For_Oneself_And_For_Groups_Are_Unchanged()
    {
        var (admin, ana, maria) = (await PersonAsync(UserRole.Admin), await PersonAsync(), await PersonAsync());
        await LeaveAsync(ana, maria);
        var own = await OkAsync<TaskResponse>(ana.Client.PostApiAsync("/api/tasks", new CreateTaskRequest("Al meu", null)), HttpStatusCode.Created);
        Assert.Null(own.Assignee);
        Assert.Empty(own.Forwards);
        var group = await OkAsync<GroupDetail>(admin.Client.PostApiAsync("/api/groups", new SaveGroupRequest($"G {Guid.NewGuid():N}"[..20], [ana.Id])));
        var task = await OkAsync<TaskResponse>(admin.Client.PostApiAsync("/api/tasks", new CreateTaskRequest("Grup", null, GroupId: group.Id)), HttpStatusCode.Created);
        Assert.Null(task.Assignee);
        // Taking a group's task is her own choice.
        Assert.Equal(ana.Id, (await OkAsync<TaskResponse>(ana.Client.PostAsync($"/api/tasks/{task.Id}/claim", null))).Assignee!.Id);
    }

    // ---------- handing over, and back ----------

    private static Task<HttpResponseMessage> HandOverAsync(Person person, params Guid[] ids) =>
        person.Client.PostApiAsync($"{Absence}/handover", new HandoverRequest(ids));

    private static async Task<HandoverResponse> HandoverAsync(Person person) =>
        (await person.Client.GetApiAsync<HandoverResponse>($"{Absence}/handover"))!;

    private static async Task<AbsenceResponse> MineAsync(Person person) => (await person.Client.GetApiAsync<AbsenceResponse>(Absence))!;

    private static Task<TaskResponse> OwnAsync(Person person, string title) =>
        OkAsync<TaskResponse>(person.Client.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null)), HttpStatusCode.Created);

    [Fact]
    public async Task Chosen_Tasks_Are_Handed_Over_Before_The_Leave_And_The_Rest_Stay()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var (given, own, stays) = (await GiveAsync(dan, ana, "Primit"), await OwnAsync(ana, "Al meu"), await OwnAsync(ana, "Rămâne"));
        // Nobody to give them to yet.
        Assert.Null((await HandoverAsync(ana)).Substitute);
        Assert.Equal(HttpStatusCode.Conflict, (await HandOverAsync(ana, given.Id)).StatusCode);

        await LeaveAsync(ana, maria, 3, 9);
        var list = await HandoverAsync(ana);
        Assert.Equal(maria.Id, list.Substitute!.Id);
        Assert.Equal([(given.Id, false), (own.Id, true), (stays.Id, true)], list.Tasks.Select(t => (t.Id, t.Own)));
        Assert.All(list.Tasks, t => Assert.Null(t.Blocked));

        var left = await OkAsync<HandoverResponse>(HandOverAsync(ana, given.Id, own.Id));
        Assert.Equal(stays.Id, Assert.Single(left.Tasks).Id);
        var marias = await SeenAsync(maria, given.Id);
        Assert.Equal((maria.Id, TaskAccess.Assignee), (marias.Assignee!.Id, marias.Access));
        Assert.Equal((true, false), (marias.Forwards[^1].HandedOver, marias.Forwards[^1].OnLeave));
        Assert.Equal((true, InboxActivityKind.HandedOver), (marias.Inbox!.Unread, marias.Inbox.Latest!.Kind));
        // Her own she can still change; the one she was given she can read. Neither is news to her.
        var (anasGiven, anasOwn) = (await SeenAsync(ana, given.Id), await SeenAsync(ana, own.Id));
        Assert.Equal((TaskAccess.Viewer, TaskAccess.Creator), (anasGiven.Access, anasOwn.Access));
        Assert.False(anasOwn.Inbox!.Unread);

        // One email for all of them, after the one saying she was chosen.
        var mails = await WaitForAsync(maria.User.Email, 2);
        Assert.Equal(2, mails.Count);
        Assert.Equal($"{ana.User.DisplayName} ți-a predat 2 task-uri", mails[1].Subject);
        Assert.Contains("• Primit", mails[1].Body);
        Assert.Contains("• Al meu", mails[1].Body);
    }

    [Fact]
    public async Task What_Cannot_Go_To_The_Substitute_Is_Marked_And_Refused_Entirely()
    {
        var (lead, ana, maria, dan) = (await PersonAsync(UserRole.Manager, "Vânzări"), await PersonAsync(), await PersonAsync(), await PersonAsync());
        var project = await ProjectAsync(lead, ana.Id);
        var outside = await GiveAsync(lead, ana, "În proiect", project.Id);
        var asked = await OwnAsync(ana, "Întrebat");
        await OkAsync<TaskResponse>(ana.Client.PostApiAsync($"/api/tasks/{asked.Id}/distribute", new { recipients = new[] { dan.Id.ToString() } }));
        var free = await OwnAsync(ana, "Liber");
        await LeaveAsync(ana, maria);
        var blocked = (await HandoverAsync(ana)).Tasks.ToDictionary(t => t.Id, t => t.Blocked);
        Assert.Equal((HandoverBlocked.OutsideProject, HandoverBlocked.WaitingForAnswers, null), (blocked[outside.Id], blocked[asked.Id], blocked[free.Id]));

        var strangers = await OwnAsync(dan, "Al lui Dan");
        foreach (var bad in new[] { outside.Id, asked.Id, strangers.Id, Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.Conflict, (await HandOverAsync(ana, free.Id, bad)).StatusCode);
        Assert.Null((await SeenAsync(ana, free.Id)).Assignee);

        // While the substitute is away too, there is nobody to hand over to.
        await LeaveAsync(maria, null);
        Assert.Null((await HandoverAsync(ana)).Substitute);
        Assert.Equal(HttpStatusCode.Conflict, (await HandOverAsync(ana, free.Id)).StatusCode);
    }

    [Fact]
    public async Task Handed_Over_Levels_Stay_Unique_On_The_Substitutes_Day()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var day = Today.AddDays(3);
        var second = await GiveAsync(dan, ana, "A2", level: 2, due: day);
        var first = await GiveAsync(dan, ana, "A1", level: 1, due: day);
        var hers = await GiveAsync(dan, maria, "M1", level: 1, due: day);
        await LeaveAsync(ana, maria);
        await OkAsync<HandoverResponse>(HandOverAsync(ana, second.Id, first.Id));
        Assert.Equal((1, 2, 3), ((await SeenAsync(dan, first.Id)).PriorityLevel, (await SeenAsync(dan, second.Id)).PriorityLevel, (await SeenAsync(dan, hers.Id)).PriorityLevel));
    }

    [Fact]
    public async Task On_Return_The_Person_Sees_What_The_Substitute_Got_Until_They_Have_Read_It()
    {
        var (dan, ana, maria) = (await PersonAsync(), await PersonAsync(), await PersonAsync());
        var own = await OwnAsync(ana, "Predat");
        await LeaveAsync(ana, maria);
        await OkAsync<HandoverResponse>(HandOverAsync(ana, own.Id));
        var given = await GiveAsync(dan, ana, "Venit între timp");
        await OkAsync<TaskResponse>(maria.Client.PostApiAsync($"/api/tasks/{own.Id}/complete", new { response = "Gata" }));
        // Not while away, and reading it then does not lose it.
        Assert.Null((await MineAsync(ana)).Summary);
        await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync($"{Absence}/summary"));
        // The period changing does not start it again.
        await LeaveAsync(ana, maria, 0, 8);

        var back = await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync(Absence));
        Assert.Equal([(given.Id, false, false, maria.Id), (own.Id, true, true, maria.Id)],
            back.Summary!.Select(t => (t.Id, t.HandedOver, t.IsCompleted, t.With!.Id)));
        Assert.Null((await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync($"{Absence}/summary"))).Summary);
        Assert.Null((await MineAsync(ana)).Summary);

        // A leave that simply ends has one too, with only its own tasks.
        await LeaveAsync(ana, maria);
        var next = await GiveAsync(dan, ana);
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == ana.Id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.AwayFrom, Today.AddDays(-3)).SetProperty(u => u.AwayUntil, Today.AddDays(-1))));
        Assert.Equal(next.Id, Assert.Single((await MineAsync(ana)).Summary!).Id);
        // Setting the next leave leaves the old one behind.
        await LeaveAsync(ana, maria);
        Assert.Null((await OkAsync<AbsenceResponse>(ana.Client.DeleteAsync(Absence))).Summary);
    }

    // ---------- the manager ----------

    private static string Of(Person person) => $"/api/team/members/{person.Id}/absence";

    [Fact]
    public async Task A_Manager_Sets_The_Leave_Of_Someone_In_The_Department()
    {
        var department = $"Dept {Guid.NewGuid():N}"[..20];
        var (boss, ana, maria) = (await PersonAsync(UserRole.Manager, department), await PersonAsync(department: department), await PersonAsync());
        var request = new SaveAbsenceRequest(Today, Today.AddDays(4), maria.Id);
        var set = await OkAsync<AbsenceResponse>(boss.Client.PutApiAsync(Of(ana), request));
        Assert.Equal((true, maria.Id), (set.Active, set.Substitute!.Id));
        Assert.True((await MineAsync(ana)).Active);
        AssertRedirected(await GiveAsync(boss, ana), ana, maria);

        // Both are told who did it, and the log records it.
        Assert.StartsWith("Concediul tău în Taskel", (await WaitForAsync(ana.User.Email, 1))[0].Subject);
        Assert.Contains($"{boss.User.DisplayName} te-a ales înlocuitor pentru {ana.User.DisplayName}", (await WaitForAsync(maria.User.Email, 1))[0].Body);
        // The same again changes nothing.
        await OkAsync<AbsenceResponse>(boss.Client.PutApiAsync(Of(ana), request));

        Assert.Null((await OkAsync<AbsenceResponse>(boss.Client.DeleteAsync(Of(ana)))).From);
        Assert.Equal("Concediul tău a fost încheiat în Taskel", (await WaitForAsync(ana.User.Email, 2))[1].Subject);
        var log = await factory.InDbAsync(db => db.AuditEntries.AsNoTracking().Where(e => e.TargetId == ana.Id && e.Action.StartsWith("absence."))
            .OrderBy(e => e.Id).ToListAsync());
        Assert.Equal([(Taskel.Api.Audit.AuditActions.AbsenceSet, (Guid?)boss.Id), (Taskel.Api.Audit.AuditActions.AbsenceEnded, (Guid?)boss.Id)],
            log.Select(e => (e.Action, e.ActorId)));
        // The summary is Ana's to read, not the manager's.
        Assert.Single((await MineAsync(ana)).Summary!);
        Assert.Null((await boss.Client.GetApiAsync<AbsenceResponse>(Of(ana)))!.Summary);
    }

    [Fact]
    public async Task Only_Their_Manager_Or_An_Administrator_Can_Set_It()
    {
        var department = $"Dept {Guid.NewGuid():N}"[..20];
        var (boss, other, admin) = (await PersonAsync(UserRole.Manager, department), await PersonAsync(UserRole.Manager, "Altul"), await PersonAsync(UserRole.Admin));
        var (ana, colleague) = (await PersonAsync(department: department), await PersonAsync(department: department));
        var request = new SaveAbsenceRequest(Today, Today, null);
        foreach (var person in new[] { other, colleague })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.GetAsync(Of(ana))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.PutApiAsync(Of(ana), request)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await person.Client.DeleteAsync(Of(ana))).StatusCode);
        }
        Assert.Null((await MineAsync(ana)).From);
        await OkAsync<AbsenceResponse>(admin.Client.PutApiAsync(Of(ana), request));
        var wrong = await boss.Client.PutApiAsync(Of(ana), new SaveAbsenceRequest(Today, Today, ana.Id));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.Client.PutApiAsync($"/api/team/members/{Guid.NewGuid()}/absence", request)).StatusCode);
    }

    [Fact]
    public async Task The_Team_Calendar_Shows_Who_Is_Away()
    {
        var department = $"Dept {Guid.NewGuid():N}"[..20];
        var (boss, ana, maria) = (await PersonAsync(UserRole.Manager, department), await PersonAsync(department: department), await PersonAsync(department: department));
        await LeaveAsync(ana, maria, 5, 12);
        async Task<CalendarMember> AnaAsync(int from, int to) => (await boss.Client.GetApiAsync<TeamCalendarResponse>(
            $"/api/team/calendar?from={Today.AddDays(from):yyyy-MM-dd}&to={Today.AddDays(to):yyyy-MM-dd}"))!.Members.Single(m => m.User.Id == ana.Id);
        var shown = await AnaAsync(0, 5);
        Assert.Equal((new AbsencePeriod(Today.AddDays(5), Today.AddDays(12)), maria.Id), (shown.Away, shown.Substitute!.Id));
        var before = await AnaAsync(0, 4);
        Assert.Equal((null, null), (before.Away, before.Substitute));
    }
}
