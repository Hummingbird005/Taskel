using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Taskel.Api.Audit;
using Taskel.Api.Auth;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>With a database of its own: the period is one for the whole server.</summary>
public class TokenExpiryApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_tokens");

    /// <summary>The emails wait until a test sends them.</summary>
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

public class TokenExpiryTests(TokenExpiryApiFactory factory) : IClassFixture<TokenExpiryApiFactory>
{
    private const string Settings = "/api/admin/settings/tokens";
    private const string Tokens = "/api/auth/tokens";

    private async Task SetPeriodAsync(int? months)
    {
        var (admin, _) = await factory.CreateAdminAsync();
        (await admin.PutApiAsync(Settings, new UpdateTokenSettingsRequest(months))).EnsureSuccessStatusCode();
    }

    private Task<int> ExpireAsync(Guid id, DateTime? at) => factory.InDbAsync(db =>
        db.ApiTokens.Where(t => t.Id == id).ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, at)));

    private static async Task<ApiTokenResponse> OneAsync(HttpClient session, Guid id) =>
        (await session.GetApiAsync<List<ApiTokenResponse>>(Tokens))!.Single(t => t.Id == id);

    private static void AssertIn(int months, DateTime? at) =>
        Assert.InRange(at!.Value, DateTime.UtcNow.AddMonths(months).AddMinutes(-1), DateTime.UtcNow.AddMonths(months).AddMinutes(1));

    private async Task<int> CleanAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TokenLifetime>().CleanAsync();
    }

    private async Task<List<AuditEntry>> RecordedAsync(Func<Task> action)
    {
        var last = await factory.InDbAsync(db => db.AuditEntries.MaxAsync(e => (long?)e.Id)) ?? 0;
        await action();
        return await factory.InDbAsync(db => db.AuditEntries.AsNoTracking().Where(e => e.Id > last).OrderBy(e => e.Id).ToListAsync());
    }

    private static List<string> Lines(AuditEntry entry) => AuditTrail.ReadChanges(entry.Changes).Select(AuditText.Line).ToList();

    [Fact]
    public async Task A_Token_Works_Until_It_Expires_And_Again_Once_Extended()
    {
        await SetPeriodAsync(TokenLifetime.DefaultMonths);
        var (session, user) = await factory.CreateUserAsync();
        var (client, token) = await factory.CreateTokenClientAsync(session);
        AssertIn(60, token.ExpiresAt);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/tasks")).StatusCode);

        var expired = DateTime.UtcNow.AddSeconds(-1);
        await ExpireAsync(token.Id, expired);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/tasks")).StatusCode);
        Assert.True((await OneAsync(session, token.Id)).Expired);

        var log = Assert.Single(await RecordedAsync(async () =>
        {
            var extended = (await (await session.PostAsync($"{Tokens}/{token.Id}/extend", null)).Content.ReadApiAsync<ApiTokenResponse>())!;
            Assert.False(extended.Expired);
            AssertIn(60, extended.ExpiresAt);
        }));
        // The same token, unchanged in the program that uses it.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/tasks")).StatusCode);
        Assert.False((await OneAsync(session, token.Id)).Expired);
        Assert.Equal((AuditActions.TokenExtended, (Guid?)user.Id, "Outlook"), (log.Action, log.ActorId, log.TargetName));
        Assert.Contains($"Expiră pe: {expired:dd.MM.yyyy} → {DateTime.UtcNow.AddMonths(60):dd.MM.yyyy}", Lines(log));
    }

    [Fact]
    public async Task Only_The_Owner_Extends_A_Token_And_Never_With_The_Token_Itself()
    {
        var (session, _) = await factory.CreateUserAsync();
        var (client, token) = await factory.CreateTokenClientAsync(session);
        var (other, _) = await factory.CreateUserAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"{Tokens}/{token.Id}/extend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync($"{Tokens}/{token.Id}/extend", null)).StatusCode);
    }

    [Fact]
    public async Task A_Shorter_Period_Shortens_The_Tokens_That_Have_More_Left()
    {
        await SetPeriodAsync(null);
        var (session, _) = await factory.CreateUserAsync();
        var (_, forever) = await factory.CreateTokenClientAsync(session, "Forever");
        Assert.Null(forever.ExpiresAt);
        var (_, soon) = await factory.CreateTokenClientAsync(session, "Soon");
        var inTenDays = DateTime.UtcNow.AddDays(10);
        await ExpireAsync(soon.Id, inTenDays);
        var (_, gone) = await factory.CreateTokenClientAsync(session, "Gone");
        await ExpireAsync(gone.Id, DateTime.UtcNow.AddDays(-1));

        var log = Assert.Single(await RecordedAsync(() => SetPeriodAsync(6)), e => e.Action == AuditActions.SettingsUpdated);
        Assert.Equal("tokens", log.TargetName);
        Assert.Contains("Valabilitatea tokenurilor: Nu expiră niciodată → 6 luni", Lines(log));
        Assert.Contains(Lines(log), l => l.StartsWith("Tokenuri scurtate: "));

        AssertIn(6, (await OneAsync(session, forever.Id)).ExpiresAt);
        Assert.InRange((await OneAsync(session, soon.Id)).ExpiresAt!.Value, inTenDays.AddSeconds(-1), inTenDays.AddSeconds(1));
        Assert.True((await OneAsync(session, gone.Id)).Expired);

        // A longer one gives nothing by itself, and neither does "never", until the token is extended.
        await SetPeriodAsync(24);
        AssertIn(6, (await OneAsync(session, forever.Id)).ExpiresAt);
        await SetPeriodAsync(null);
        AssertIn(6, (await OneAsync(session, forever.Id)).ExpiresAt);
        (await session.PostAsync($"{Tokens}/{forever.Id}/extend", null)).EnsureSuccessStatusCode();
        Assert.Null((await OneAsync(session, forever.Id)).ExpiresAt);
    }

    [Fact]
    public async Task An_Expired_Token_Is_Deleted_After_A_Month()
    {
        var (session, user) = await factory.CreateUserAsync();
        var (_, old) = await factory.CreateTokenClientAsync(session, "Old");
        var (_, recent) = await factory.CreateTokenClientAsync(session, "Recent");
        var (_, forever) = await factory.CreateTokenClientAsync(session, "Forever");
        await ExpireAsync(old.Id, DateTime.UtcNow.AddDays(-31));
        await ExpireAsync(recent.Id, DateTime.UtcNow.AddDays(-29));
        await ExpireAsync(forever.Id, null);

        var log = Assert.Single(await RecordedAsync(async () => Assert.Equal(1, await CleanAsync())));
        Assert.Equal((AuditActions.TokenExpired, AuditActor.System, "Old"), (log.Action, log.Actor, log.TargetName));
        Assert.Contains($"Expiră pe: {DateTime.UtcNow.AddDays(-31):dd.MM.yyyy}", Lines(log));
        Assert.Equal(["Forever", "Recent"],
            (await session.GetApiAsync<List<ApiTokenResponse>>(Tokens))!.Select(t => t.Name).Order());

        // Revoking one that expired long ago is still a revocation, by its owner.
        await ExpireAsync(recent.Id, DateTime.UtcNow.AddDays(-31));
        var revoked = Assert.Single(await RecordedAsync(() => session.DeleteAsync($"{Tokens}/{recent.Id}")));
        Assert.Equal((AuditActions.TokenRevoked, (Guid?)user.Id), (revoked.Action, revoked.ActorId));
    }

    [Fact]
    public async Task Only_Administrators_Choose_The_Period_And_It_Must_Make_Sense()
    {
        var (person, user) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(user.Id, UserRole.Manager, "Vânzări");
        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync(Settings)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PutApiAsync(Settings, new UpdateTokenSettingsRequest(1))).StatusCode);

        var (admin, _) = await factory.CreateAdminAsync();
        foreach (var body in new[] { "{}", """{"validMonths":0}""", """{"validMonths":-3}""", """{"validMonths":1201}""" })
        {
            var refused = await admin.PutAsync(Settings, new StringContent(body, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        // Nothing saved, or something that cannot be read: the default, never "forever".
        await factory.InDbAsync(db => db.Settings.Where(s => s.Key == TokenLifetime.Setting).ExecuteDeleteAsync());
        Assert.Equal(new TokenSettingsResponse(60, 60, 1200), await admin.GetApiAsync<TokenSettingsResponse>(Settings));
        await factory.InDbAsync(async db =>
        {
            db.Settings.Add(new AppSetting { Key = TokenLifetime.Setting, Value = "ceva" });
            return await db.SaveChangesAsync();
        });
        Assert.Equal(60, (await admin.GetApiAsync<TokenSettingsResponse>(Settings))!.ValidMonths);
    }

    private async Task<T> WithAsync<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>Looks for tokens about to expire as if <paramref name="later"/> had passed.</summary>
    private Task<int> WarnAsync(TimeSpan later = default) => WithAsync<TokenNotifier, int>(n => n.WarnAsync(DateTime.UtcNow + later));

    private Task<List<OutgoingEmail>> WaitingAsync(Guid userId) =>
        factory.InDbAsync(db => db.OutgoingEmails.AsNoTracking().Where(e => e.RecipientId == userId).OrderBy(e => e.Id).ToListAsync());

    private async Task SendAllAsync()
    {
        while (await WithAsync<NotificationSender, SendOutcome>(s => s.SendNextAsync(DateTime.UtcNow)) != SendOutcome.Nothing) { }
    }

    [Fact]
    public async Task The_Owner_Is_Told_Two_Weeks_Before_And_On_The_Last_Day_Once_Each()
    {
        var (session, user) = await factory.CreateUserAsync();
        var (_, token) = await factory.CreateTokenClientAsync(session, "Laptop <birou>");
        await ExpireAsync(token.Id, DateTime.UtcNow.AddDays(15));
        await WarnAsync();
        Assert.Empty(await WaitingAsync(user.Id));

        // Telling is not something the audit log records.
        Assert.Empty(await RecordedAsync(async () =>
        {
            await WarnAsync(TimeSpan.FromDays(1.5));
            await WarnAsync(TimeSpan.FromDays(1.6));
        }));
        var first = Assert.Single(await WaitingAsync(user.Id));
        Assert.Equal(token.Id, first.TokenId);
        Assert.Contains("„Laptop <birou>” expiră pe ", first.Subject);
        Assert.Contains("https://taskel.test.invalid/?view=integrations", first.Body);
        Assert.Contains("https://taskel.test.invalid/?view=integrations", first.HtmlBody);
        Assert.Contains("Laptop &lt;birou&gt;", first.HtmlBody);
        Assert.DoesNotContain("<birou>", first.HtmlBody);

        await WarnAsync(TimeSpan.FromDays(14.5));
        await WarnAsync(TimeSpan.FromDays(14.6));
        Assert.Equal(2, (await WaitingAsync(user.Id)).Count);
        await SendAllAsync();
        Assert.Equal(2, factory.Emails.NotificationsTo(user.Email).Count);

        // Once extended, it is told again the next time it is about to expire.
        (await session.PostAsync($"{Tokens}/{token.Id}/extend", null)).EnsureSuccessStatusCode();
        await ExpireAsync(token.Id, DateTime.UtcNow.AddHours(5));
        await WarnAsync();
        await WarnAsync();
        Assert.Single(await WaitingAsync(user.Id));
    }

    [Fact]
    public async Task A_Warning_Is_Not_Sent_Once_The_Token_Is_Extended_Or_Revoked()
    {
        var (session, user) = await factory.CreateUserAsync();
        var (_, extended) = await factory.CreateTokenClientAsync(session, "Extended");
        var (_, revoked) = await factory.CreateTokenClientAsync(session, "Revoked");
        var (_, kept) = await factory.CreateTokenClientAsync(session, "Kept");
        foreach (var token in new[] { extended, revoked, kept }) await ExpireAsync(token.Id, DateTime.UtcNow.AddDays(3));
        await WarnAsync();
        Assert.Equal(3, (await WaitingAsync(user.Id)).Count);

        (await session.PostAsync($"{Tokens}/{extended.Id}/extend", null)).EnsureSuccessStatusCode();
        await SendOneAsync(extended.Id);
        Assert.Empty(factory.Emails.NotificationsTo(user.Email));

        (await session.DeleteAsync($"{Tokens}/{revoked.Id}")).EnsureSuccessStatusCode();
        await WithAsync<NotificationSender, int>(async s => { await s.TidyAsync(DateTime.UtcNow); return 0; });
        Assert.Equal(kept.Id, Assert.Single(await WaitingAsync(user.Id)).TokenId);
        await SendAllAsync();
        Assert.Contains("„Kept”", Assert.Single(factory.Emails.NotificationsTo(user.Email)).Subject);
    }

    /// <summary>Sends the email about one token, before any other.</summary>
    private async Task SendOneAsync(Guid tokenId)
    {
        await factory.InDbAsync(db => db.OutgoingEmails.Where(e => e.TokenId == tokenId)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTime.UtcNow.AddDays(-1))));
        Assert.Equal(SendOutcome.Dropped, await WithAsync<NotificationSender, SendOutcome>(s => s.SendNextAsync(DateTime.UtcNow)));
    }

    [Fact]
    public async Task Nobody_Is_Told_Who_Left_Or_Wants_No_Emails_And_Nothing_About_An_Expired_Token()
    {
        var (quietSession, quiet) = await factory.CreateUserAsync();
        var (_, quietToken) = await factory.CreateTokenClientAsync(quietSession);
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == quiet.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailNotifications, false)));
        var (leftSession, left) = await factory.CreateUserAsync();
        var (_, leftToken) = await factory.CreateTokenClientAsync(leftSession);
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == left.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.LeftAt, DateTime.UtcNow)));
        var (lateSession, late) = await factory.CreateUserAsync();
        var (_, lateToken) = await factory.CreateTokenClientAsync(lateSession);
        await ExpireAsync(quietToken.Id, DateTime.UtcNow.AddDays(3));
        await ExpireAsync(leftToken.Id, DateTime.UtcNow.AddDays(3));
        await ExpireAsync(lateToken.Id, DateTime.UtcNow.AddMinutes(-1));

        await WarnAsync();
        foreach (var id in new[] { quiet.Id, left.Id, late.Id }) Assert.Empty(await WaitingAsync(id));

        // Not taken for told: with the notifications on again, the warning comes.
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == quiet.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailNotifications, true)));
        await WarnAsync();
        Assert.Single(await WaitingAsync(quiet.Id));
    }

    [Fact]
    public async Task A_Program_Learns_When_Its_Token_Expires_And_That_It_Did()
    {
        var (session, _) = await factory.CreateUserAsync();
        var (client, token) = await factory.CreateTokenClientAsync(session);
        var soon = DateTime.UtcNow.AddDays(2);
        await ExpireAsync(token.Id, soon);
        Assert.InRange((await client.GetApiAsync<CurrentTokenResponse>("/api/auth/token"))!.ExpiresAt!.Value, soon.AddSeconds(-1), soon.AddSeconds(1));
        // Only for a token: a browser session has none.
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/auth/token")).StatusCode);

        await ExpireAsync(token.Id, DateTime.UtcNow.AddSeconds(-1));
        var refused = await client.GetAsync("/api/outlook/recipients");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        var text = await refused.Content.ReadAsStringAsync();
        Assert.Equal(ApiTokens.ExpiredCode, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
        // The macro reads only the beginning of an answer.
        Assert.Contains(ApiTokens.ExpiredCode, text[..Math.Min(300, text.Length)]);

        // A revoked token gives no reason.
        (await session.DeleteAsync($"{Tokens}/{token.Id}")).EnsureSuccessStatusCode();
        var unknown = await client.GetAsync("/api/outlook/recipients");
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Empty(await unknown.Content.ReadAsStringAsync());
    }
}
