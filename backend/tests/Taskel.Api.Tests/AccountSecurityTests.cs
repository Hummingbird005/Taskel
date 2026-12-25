using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>
/// Who can become the first administrator, what ends when a local account passes to Active Directory, the limit on
/// creating accounts, and the headers of every answer.
/// </summary>
[Collection(ApiCollection.Name)]
public class AccountSecurityTests(TaskelApiFactory factory)
{
    private const string Code = "cod-de-instalare-1";
    private const string Password = "long-enough-password";

    private static string NewAdmin() => $"admin-{Guid.NewGuid():N}@example.com";

    private WebApplicationFactory<Program> Server(string admin, string? code, bool open) => factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Auth:AdminEmails:0", admin);
        b.UseSetting("Auth:AllowLocalRegistration", open ? "true" : "false");
        if (code is not null) b.UseSetting("Auth:SetupCode", code);
    });

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string? code = null) =>
        client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password, code));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Configured_Administrator_Creates_Their_Account_Only_With_The_Setup_Code(bool open)
    {
        var admin = NewAdmin();
        using var server = Server(admin.ToUpperInvariant(), Code, open);
        var client = server.CreateClient();
        Assert.True((await client.GetFromJsonAsync<AuthOptionsResponse>("/api/auth/options"))!.AdminSetup);

        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(client, admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(client, admin, "alt-cod-de-instalare")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Null(await factory.GetPasswordHashAsync(admin));

        var created = await RegisterAsync(client, admin, $" {Code} ");
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(UserRole.Admin, (await created.Content.ReadApiAsync<UserResponse>())!.Role);
        Assert.False((await client.GetFromJsonAsync<AuthOptionsResponse>("/api/auth/options"))!.AdminSetup);
        // The code makes no second account at the address, and opens the door to nobody else.
        Assert.Equal(HttpStatusCode.Conflict, (await RegisterAsync(server.CreateClient(), admin, Code)).StatusCode);
        Assert.Equal(open ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await RegisterAsync(server.CreateClient(), NewAdmin(), Code)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("scurt")]
    public async Task Without_A_Usable_Setup_Code_Nobody_Registers_An_Administrators_Address(string? configured)
    {
        var admin = NewAdmin();
        using var server = Server(admin, configured, open: true);
        var client = server.CreateClient();

        Assert.False((await client.GetFromJsonAsync<AuthOptionsResponse>("/api/auth/options"))!.AdminSetup);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(client, admin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAsync(client, admin, configured ?? "")).StatusCode);
        // Everyone else still can, where registration is open.
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(client, NewAdmin())).StatusCode);
    }

    [Fact]
    public void Registration_Is_Closed_Unless_Opened() => Assert.False(new Directory.AuthOptions().AllowLocalRegistration);

    [Fact]
    public async Task Creating_Accounts_Is_Limited_Like_Signing_In()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("Auth:LoginAttemptsPerMinute", "2"));
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++) statuses.Add((await RegisterAsync(limited.CreateClient(), NewAdmin())).StatusCode);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
    }

    [Fact]
    public async Task When_The_Directory_Takes_Over_A_Local_Account_Its_Old_Sessions_And_Tokens_End()
    {
        var name = $"u{Guid.NewGuid():N}"[..16];
        var account = factory.Directory.AddAccount(name, "Domain-Pass-1");
        // Someone else made a local account with this person's address, and stays signed in.
        var stranger = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync(stranger, account.Email)).StatusCode);
        var (token, created) = await factory.CreateTokenClientAsync(stranger);
        Assert.Equal(HttpStatusCode.OK, (await token.GetAsync("/api/tasks")).StatusCode);

        var person = factory.CreateClient();
        var signIn = new DirectoryLoginRequest(name, "Domain-Pass-1");
        Assert.Equal(HttpStatusCode.OK, (await person.PostAsJsonAsync("/api/auth/login/directory", signIn)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await token.GetAsync("/api/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await person.GetAsync("/api/tasks")).StatusCode);
        Assert.True(await factory.InDbAsync(db => db.AuditEntries.AnyAsync(e => e.Action == AuditActions.TokenRevoked && e.TargetId == created.Id)));

        // Signing in again elsewhere ends nothing: it is the same account now.
        var elsewhere = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await elsewhere.PostAsJsonAsync("/api/auth/login/directory", signIn)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await person.GetAsync("/api/tasks")).StatusCode);
    }

    [Fact]
    public async Task A_Session_From_Before_Someone_Left_Does_Not_Come_Back_With_Them()
    {
        var (person, user) = await factory.CreateUserAsync();
        var (admin, adminUser) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(adminUser.Id, UserRole.Admin, null);
        // Does not look at its answers, so it keeps the cookie it is told to drop.
        var cookie = (await person.GetAsync("/api/auth/me")).RequestMessage!.Headers.GetValues("Cookie").First();
        var kept = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        kept.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.OK, (await kept.GetAsync("/api/auth/me")).StatusCode);

        (await admin.PostAsync($"/api/admin/users/{user.Id}/leave", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/admin/users/{user.Id}/reactivate", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Unauthorized, (await kept.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(user.Email, "test-password-123"))).StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/options")]
    [InlineData("/api/tasks")]
    [InlineData("/api/no-such-thing")]
    public async Task Every_Answer_Carries_The_Security_Headers(string address)
    {
        var headers = (await factory.CreateClient().GetAsync(address)).Headers;
        Assert.Equal("nosniff", headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(SecurityHeaders.ContentPolicy, headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("same-origin", headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task Outside_Development_Browsers_Are_Told_To_Use_Only_Https()
    {
        using var production = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        var client = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://taskel.test.invalid") });
        Assert.True((await client.GetAsync("/api/auth/options")).Headers.Contains("Strict-Transport-Security"));
    }
}
