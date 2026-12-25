using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Audit;
using Taskel.Api.Auth;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>With a database of its own: the period is one for the whole server.</summary>
public class TokenExpiryApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_tokens");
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
}
