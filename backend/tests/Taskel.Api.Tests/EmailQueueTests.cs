using System.Net;
using System.Net.Http.Json;
using MailKit.Net.Smtp;
using MimeKit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Integrations;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>A server whose background worker does not run: the tests send, at the time they choose.</summary>
public class EmailQueueApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_email_queue");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            foreach (var worker in services.Where(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(NotificationWorker)).ToList())
                services.Remove(worker);
        });
    }
}

public class EmailQueueTests(EmailQueueApiFactory factory) : IClassFixture<EmailQueueApiFactory>, IAsyncLifetime
{
    public Task InitializeAsync() => factory.InDbAsync(db => db.OutgoingEmails.ExecuteDeleteAsync());
    public Task DisposeAsync() => Task.CompletedTask;

    private static EmailSendException Error(EmailFailure failure, string reason = "Connection refused") =>
        new("The SMTP server did not accept the message.", new IOException(reason), failure);

    private async Task<T> SenderAsync<T>(Func<NotificationSender, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<NotificationSender>());
    }

    /// <summary>Sends the next one as if <paramref name="later"/> had passed.</summary>
    private Task<SendOutcome> SendAsync(TimeSpan later = default) => SenderAsync(s => s.SendNextAsync(DateTime.UtcNow + later));

    private Task TidyAsync(TimeSpan later = default) => SenderAsync(async s => { await s.TidyAsync(DateTime.UtcNow + later); return 0; });

    private Task<List<OutgoingEmail>> RowsAsync() => factory.InDbAsync(db => db.OutgoingEmails.AsNoTracking().OrderBy(e => e.Id).ToListAsync());

    /// <summary>A task given to someone: one email waits for them.</summary>
    private async Task<(HttpClient Giver, HttpClient Receiver, UserResponse To, TaskResponse Task)> GiveAsync(string title = "Ofertă")
    {
        var (giver, _) = await factory.CreateUserAsync();
        var (receiver, to) = await factory.CreateUserAsync();
        var response = await giver.PostApiAsync("/api/tasks", new CreateTaskRequest(title, null, AssigneeId: to.Id));
        response.EnsureSuccessStatusCode();
        return (giver, receiver, to, (await response.Content.ReadApiAsync<TaskResponse>())!);
    }

    [Fact]
    public async Task An_Email_Waits_In_The_Database_And_Its_Text_Goes_When_It_Is_Sent()
    {
        var (_, _, to, task) = await GiveAsync();

        var row = Assert.Single(await RowsAsync());
        Assert.Equal((to.Id, task.Id, 0), (row.RecipientId, row.TaskId!.Value, row.Attempts));
        Assert.Equal(NotificationSender.GiveUpAfter, row.GiveUpAt - row.CreatedAt);

        Assert.Equal(SendOutcome.Sent, await SendAsync());
        var mail = Assert.Single(factory.Emails.NotificationsTo(to.Email));
        Assert.Equal((row.Subject, row.Body, row.HtmlBody), (mail.Subject, mail.Body, mail.HtmlBody));
        Assert.Empty(await RowsAsync());
        Assert.Equal(SendOutcome.Nothing, await SendAsync());
    }

    [Fact]
    public async Task What_Waited_When_The_Server_Stopped_Is_Sent_When_It_Starts()
    {
        var (_, _, to, _) = await GiveAsync();

        await using var restarted = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddHostedService<NotificationWorker>()));
        restarted.CreateClient().Dispose();

        for (var i = 0; i < 200 && (await RowsAsync()).Count > 0; i++) await Task.Delay(30);
        Assert.Single(factory.Emails.NotificationsTo(to.Email));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task A_Mail_Server_That_Is_Down_Is_Tried_Again_And_Then_Works()
    {
        var (_, _, to, _) = await GiveAsync();
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Server));

        Assert.Equal(SendOutcome.ServerFailed, await SendAsync());
        var row = Assert.Single(await RowsAsync());
        Assert.Equal((1, "Connection refused"), (row.Attempts, row.LastError));
        Assert.Null(row.FailedAt);
        Assert.Null(row.LeasedUntil);
        // Not before its time.
        Assert.Equal(SendOutcome.Nothing, await SendAsync(TimeSpan.FromSeconds(50)));

        factory.Emails.StopFailingFor(to.Email);
        Assert.Equal(SendOutcome.Sent, await SendAsync(TimeSpan.FromSeconds(70)));
        Assert.Single(factory.Emails.NotificationsTo(to.Email));
    }

    [Fact]
    public async Task It_Is_Given_Up_After_A_Day_And_Deleted_After_A_Week()
    {
        var (_, _, to, _) = await GiveAsync();
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Server));

        // Every minute of the day.
        var attempts = new List<int>();
        for (var minute = 0; minute <= 25 * 60; minute++)
        {
            if (minute > 30 && minute % 5 != 0) continue;
            if (await SendAsync(TimeSpan.FromMinutes(minute)) == SendOutcome.ServerFailed) attempts.Add(minute);
        }
        Assert.Equal([0, 1, 6, 21], attempts.Take(4));
        Assert.All(attempts.Skip(3).Zip(attempts.Skip(4)), pair => Assert.InRange(pair.Second - pair.First, 60, 65));
        Assert.InRange(attempts[^1], 22 * 60, 24 * 60);

        var row = Assert.Single(await RowsAsync());
        Assert.NotNull(row.FailedAt);
        Assert.Equal("Connection refused", row.LastError);

        await TidyAsync(TimeSpan.FromDays(7));
        Assert.Single(await RowsAsync());
        await TidyAsync(TimeSpan.FromDays(8.1));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task One_That_Waited_Too_Long_Is_Not_Sent_Even_If_The_Server_Works()
    {
        var (_, _, to, _) = await GiveAsync();

        Assert.Equal(SendOutcome.Nothing, await SendAsync(TimeSpan.FromHours(25)));
        await TidyAsync(TimeSpan.FromHours(25));

        Assert.NotNull(Assert.Single(await RowsAsync()).FailedAt);
        Assert.Empty(factory.Emails.NotificationsTo(to.Email));
    }

    [Fact]
    public async Task A_Refused_Address_Is_Given_Up_At_Once_And_Does_Not_Hold_Up_The_Others()
    {
        var (_, _, refused, _) = await GiveAsync();
        var (_, _, busy, _) = await GiveAsync();
        var (_, _, fine, _) = await GiveAsync();
        factory.Emails.FailFor(refused.Email, () => Error(EmailFailure.Refused, "No such user"));
        factory.Emails.FailFor(busy.Email, () => Error(EmailFailure.Temporary, "Try later"));

        Assert.Equal(SendOutcome.NotTaken, await SendAsync());
        Assert.Equal(SendOutcome.NotTaken, await SendAsync());
        Assert.Equal(SendOutcome.Sent, await SendAsync());

        var rows = await RowsAsync();
        Assert.Equal(2, rows.Count);
        Assert.NotNull(rows.Single(r => r.RecipientId == refused.Id).FailedAt);
        Assert.Null(rows.Single(r => r.RecipientId == busy.Id).FailedAt);
        Assert.Single(factory.Emails.NotificationsTo(fine.Email));
    }

    [Fact]
    public async Task It_Is_Not_Sent_To_Someone_It_No_Longer_Concerns()
    {
        var moved = await GiveAsync("Mutat la altcineva");
        var (_, other) = await factory.CreateUserAsync();
        (await moved.Giver.PutApiAsync($"/api/tasks/{moved.Task.Id}/assignee", new AssignTaskRequest(other.Id))).EnsureSuccessStatusCode();
        var off = await GiveAsync("Notificări oprite");
        (await off.Receiver.PutApiAsync("/api/notifications", new UpdateNotificationSettingsRequest(false))).EnsureSuccessStatusCode();
        var left = await GiveAsync("Plecat");
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == left.To.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LeftAt, DateTime.UtcNow)));
        var deleted = await GiveAsync("Șters");
        (await deleted.Giver.DeleteAsync($"/api/tasks/{deleted.Task.Id}")).EnsureSuccessStatusCode();

        var outcomes = new List<SendOutcome>();
        while (outcomes.LastOrDefault() != SendOutcome.Nothing || outcomes.Count == 0) outcomes.Add(await SendAsync());

        Assert.Equal(4, outcomes.Count(o => o == SendOutcome.Dropped));
        Assert.Single(factory.Emails.NotificationsTo(other.Email));
        foreach (var person in new[] { moved.To, off.To, left.To, deleted.To })
            Assert.Empty(factory.Emails.NotificationsTo(person.Email));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task A_Project_Email_Is_Not_Sent_To_Someone_Taken_Out_Of_It()
    {
        var (lead, leadUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(leadUser.Id, UserRole.Manager, "Vânzări");
        var (_, stays) = await factory.CreateUserAsync();
        var (_, goes) = await factory.CreateUserAsync();
        foreach (var person in new[] { stays, goes }) await factory.SetRoleAsync(person.Id, UserRole.User, "Vânzări");
        var created = await lead.PostApiAsync("/api/projects", new SaveProjectRequest("Proiect", null, leadUser.Id, null, null, [stays.Id, goes.Id], []));
        var project = (await created.Content.ReadApiAsync<ProjectDetail>())!;
        await factory.InDbAsync(db => db.ProjectMembers.Where(m => m.ProjectId == project.Id && m.UserId == goes.Id).ExecuteDeleteAsync());

        SendOutcome[] outcomes = [await SendAsync(), await SendAsync()];

        Assert.Equal([SendOutcome.Sent, SendOutcome.Dropped], outcomes.Order());
        Assert.Single(factory.Emails.NotificationsTo(stays.Email));
        Assert.Empty(factory.Emails.NotificationsTo(goes.Email));
    }

    [Fact]
    public async Task The_Text_Of_A_Given_Up_Email_Goes_With_Its_Task()
    {
        var (giver, _, to, task) = await GiveAsync();
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Refused));
        await SendAsync();
        (await giver.DeleteAsync($"/api/tasks/{task.Id}")).EnsureSuccessStatusCode();

        await TidyAsync();

        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task Two_Servers_Never_Send_The_Same_Email()
    {
        var people = new List<UserResponse>();
        for (var i = 0; i < 6; i++) people.Add((await GiveAsync()).To);

        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SendAsync()));
        // One that lost the race for a row finds nothing: the rest go now.
        while (await SendAsync() != SendOutcome.Nothing) { }

        Assert.All(people, p => Assert.Single(factory.Emails.NotificationsTo(p.Email)));
    }

    [Fact]
    public async Task One_Left_Halfway_By_A_Server_That_Stopped_Is_Sent_Later()
    {
        var (_, _, to, _) = await GiveAsync();
        await factory.InDbAsync(db => db.OutgoingEmails.ExecuteUpdateAsync(s => s.SetProperty(e => e.LeasedUntil, DateTime.UtcNow.AddMinutes(5))));

        Assert.Equal(SendOutcome.Nothing, await SendAsync(TimeSpan.FromMinutes(4)));
        Assert.Equal(SendOutcome.Sent, await SendAsync(TimeSpan.FromMinutes(6)));
        Assert.Single(factory.Emails.NotificationsTo(to.Email));
    }

    [Fact]
    public async Task Stopping_While_Sending_Leaves_The_Email_Due()
    {
        var (_, _, to, _) = await GiveAsync();
        using var stopping = new CancellationTokenSource();
        factory.Emails.FailFor(to.Email, () => { stopping.Cancel(); return new OperationCanceledException(stopping.Token); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SenderAsync(s => s.SendNextAsync(DateTime.UtcNow, stopping.Token)));

        factory.Emails.StopFailingFor(to.Email);
        Assert.Equal(0, Assert.Single(await RowsAsync()).Attempts);
        Assert.Equal(SendOutcome.Sent, await SendAsync());
    }

    [Fact]
    public async Task Saving_The_Mail_Settings_Tries_The_Waiting_Ones_At_Once()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var (_, _, to, _) = await GiveAsync();
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Server));
        await SendAsync();
        factory.Emails.StopFailingFor(to.Email);
        Assert.Equal(SendOutcome.Nothing, await SendAsync());

        (await admin.DeleteAsync("/api/admin/integrations/email")).EnsureSuccessStatusCode();

        Assert.True(factory.Services.GetRequiredService<NotificationQueue>().TakeResumed());
        Assert.Equal(SendOutcome.Sent, await SendAsync());
    }

    [Fact]
    public async Task Turning_Notifications_Off_Drops_What_Waits()
    {
        var (_, admin) = await factory.CreateAdminAsync();
        var (_, _, to, _) = await GiveAsync();
        var settings = factory.Services.GetRequiredService<IntegrationSettings>();
        var changed = settings.EmailCopy();
        changed.Notifications.Enabled = false;
        await settings.SaveEmailAsync(changed, null, admin.Id);
        try
        {
            Assert.Equal(SendOutcome.Nothing, await SendAsync());
            await TidyAsync();
            Assert.Empty(await RowsAsync());
        }
        finally
        {
            await settings.ResetAsync(IntegrationKinds.Email);
        }
        Assert.Empty(factory.Emails.NotificationsTo(to.Email));
    }

    private const string Status = "/api/admin/outgoing-emails";

    [Fact]
    public async Task An_Administrator_Sees_What_Failed_But_Not_What_It_Says()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var (_, _, refused, _) = await GiveAsync("Titlu-secret");
        var (_, _, down, _) = await GiveAsync("Titlu-secret");
        factory.Emails.FailFor(refused.Email, () => Error(EmailFailure.Refused, "No such user"));
        factory.Emails.FailFor(down.Email, () => Error(EmailFailure.Server, "Connection refused"));
        await SendAsync();
        await SendAsync();

        var raw = await admin.GetStringAsync(Status);
        Assert.DoesNotContain("Titlu-secret", raw);
        var status = (await admin.GetApiAsync<OutgoingEmailsResponse>(Status))!;
        Assert.Equal((true, 1, false, "Connection refused", 1, 0),
            (status.Sending, status.Waiting, status.Stuck, status.LastError, status.Failed, status.FailedByServer));
        var failed = Assert.Single(status.FailedEmails);
        Assert.Equal((refused.Email, "No such user"), (failed.Email, failed.Reason));

        // A day later the other one is given up too, because of the server.
        await TidyAsync(TimeSpan.FromHours(25));
        status = (await admin.GetApiAsync<OutgoingEmailsResponse>(Status))!;
        Assert.Equal((0, 2, 1), (status.Waiting, status.Failed, status.FailedByServer));
    }

    [Fact]
    public async Task Only_A_Mail_Server_That_Does_Not_Work_For_An_Hour_Is_A_Warning()
    {
        var (_, _, to, _) = await GiveAsync();
        Task<bool> StuckAsync(double minutes) =>
            SenderAsync(async s => (await s.StatusAsync(DateTime.UtcNow.AddMinutes(minutes))).Stuck);

        // Never tried, as when no server is set.
        Assert.False(await StuckAsync(59));
        Assert.True(await StuckAsync(61));
        // One address told to wait is not the server.
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Temporary, "Greylisted"));
        await SendAsync();
        Assert.False(await StuckAsync(61));
        factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Server));
        await SendAsync(TimeSpan.FromMinutes(2));
        Assert.True(await StuckAsync(61));
    }

    [Fact]
    public async Task A_Failed_Email_Can_Be_Tried_Again_Or_Discarded()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var people = new List<UserResponse>();
        for (var i = 0; i < 3; i++)
        {
            var to = (await GiveAsync()).To;
            factory.Emails.FailFor(to.Email, () => Error(EmailFailure.Refused));
            await SendAsync();
            factory.Emails.StopFailingFor(to.Email);
            people.Add(to);
        }
        var ids = (await RowsAsync()).ToDictionary(r => r.RecipientId, r => r.Id);

        var retried = await admin.PostApiAsync($"{Status}/retry", new OutgoingEmailsRequest([ids[people[0].Id]]));
        var status = (await retried.Content.ReadApiAsync<OutgoingEmailsResponse>())!;
        Assert.Equal((1, 2), (status.Waiting, status.Failed));
        var row = (await RowsAsync()).Single(r => r.RecipientId == people[0].Id);
        Assert.Equal(0, row.Attempts);
        Assert.InRange(row.GiveUpAt, DateTime.UtcNow.AddHours(23.9), DateTime.UtcNow.AddHours(24));
        Assert.Equal(SendOutcome.Sent, await SendAsync());
        Assert.Single(factory.Emails.NotificationsTo(people[0].Email));

        // One that waits is not deleted, even when named.
        var (_, _, waiting, _) = await GiveAsync();
        var waitingId = (await RowsAsync()).Single(r => r.RecipientId == waiting.Id).Id;
        var discarded = await admin.PostApiAsync($"{Status}/discard", new OutgoingEmailsRequest([ids[people[1].Id], waitingId]));
        status = (await discarded.Content.ReadApiAsync<OutgoingEmailsResponse>())!;
        Assert.Equal((1, 1), (status.Waiting, status.Failed));

        await admin.PostApiAsync($"{Status}/retry", new OutgoingEmailsRequest(null));
        Assert.Equal([SendOutcome.Sent, SendOutcome.Sent], [await SendAsync(), await SendAsync()]);
        Assert.Empty(factory.Emails.NotificationsTo(people[1].Email));
        Assert.Single(factory.Emails.NotificationsTo(people[2].Email));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task Only_Administrators_Reach_The_Unsent_Emails_And_All_Must_Be_Said()
    {
        var (person, user) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(user.Id, UserRole.Manager, "Vânzări");
        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync(Status)).StatusCode);
        foreach (var action in new[] { "retry", "discard" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await person.PostApiAsync($"{Status}/{action}", new OutgoingEmailsRequest(null))).StatusCode);
            var (admin, _) = await factory.CreateAdminAsync();
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{Status}/{action}", new { })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Status)).StatusCode);
    }

    [Fact]
    public void A_Server_That_Keeps_Failing_Is_Left_Alone_For_A_While()
    {
        var now = DateTime.UtcNow;
        var pause = new ServerPause();
        double Fail()
        {
            pause.Record(SendOutcome.ServerFailed, now);
            return pause.LeftAt(now).TotalMinutes;
        }

        Assert.Equal([0, 0, 1, 5, 15, 15], [Fail(), Fail(), Fail(), Fail(), Fail(), Fail()]);
        pause.Record(SendOutcome.Dropped, now);
        Assert.NotEqual(TimeSpan.Zero, pause.LeftAt(now));
        // The server answered, even if it refused the message.
        pause.Record(SendOutcome.NotTaken, now);
        Assert.Equal(TimeSpan.Zero, pause.LeftAt(now));
        Assert.Equal(0, Fail());
    }

    [Theory]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, 550, "5.1.1 No such user", EmailFailure.Refused)]
    [InlineData(SmtpErrorCode.MessageNotAccepted, 552, "Too big", EmailFailure.Refused)]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, 450, "4.2.0 Greylisted", EmailFailure.Temporary)]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, 550, "5.7.1 Relaying denied", EmailFailure.Temporary)]
    [InlineData(SmtpErrorCode.RecipientNotAccepted, 530, "Authentication required", EmailFailure.Server)]
    [InlineData(SmtpErrorCode.SenderNotAccepted, 550, "Not your address", EmailFailure.Server)]
    public void An_Answer_Of_The_Mail_Server_Says_Whether_To_Try_Again(SmtpErrorCode code, int status, string message, EmailFailure expected) =>
        Assert.Equal(expected, SmtpEmailSender.FailureOf(new SmtpCommandException(code, (SmtpStatusCode)status, message)));

    [Fact]
    public void An_Address_That_Is_Not_One_Is_Refused_And_No_Connection_Is_The_Server()
    {
        var notAnAddress = Assert.Throws<ParseException>(() => MailboxAddress.Parse("nu e adresa@@"));
        Assert.Equal(EmailFailure.Refused, SmtpEmailSender.FailureOf(notAnAddress));
        Assert.Equal(EmailFailure.Server, SmtpEmailSender.FailureOf(new System.Net.Sockets.SocketException(111)));
    }
}
