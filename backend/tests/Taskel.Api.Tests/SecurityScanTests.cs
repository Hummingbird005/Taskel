using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Auth;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>What the security scan of December 2026 found: each of these worked before.</summary>
[Collection(ApiCollection.Name)]
public class SecurityScanTests(TaskelApiFactory factory)
{
    private const string Password = "long-enough-password";

    private static string NewEmail() => $"scan-{Guid.NewGuid():N}@example.com";

    /// <summary>A browser that keeps no cookies, so that a test can hold on to one.</summary>
    private static HttpClient Bare(WebApplicationFactory<Program> server) =>
        server.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, HttpMethod method, string path, string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", cookie);
        return (await client.SendAsync(request)).StatusCode;
    }

    private static async Task<string> CookieAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("taskel.auth=")).Split(';')[0];
    }

    [Fact]
    public async Task Signing_Out_Ends_The_Session_For_Every_Copy_Of_Its_Cookie_And_No_Other()
    {
        var client = Bare(factory);
        var email = NewEmail();
        var here = await CookieAsync(client, "/api/auth/register", new RegisterRequest(email, Password));
        var elsewhere = await CookieAsync(client, "/api/auth/login", new LoginRequest(email, Password));
        // Another server on the same database, which has not seen the session yet.
        using var other = factory.WithWebHostBuilder(_ => { });
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Get, "/api/tasks", here));

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(client, HttpMethod.Post, "/api/auth/logout", here));

        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(client, HttpMethod.Get, "/api/tasks", here));
        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(Bare(other), HttpMethod.Get, "/api/tasks", here));
        Assert.Equal(HttpStatusCode.OK, await SendAsync(client, HttpMethod.Get, "/api/tasks", elsewhere));
    }

    [Fact]
    public async Task Ended_Sessions_Are_Forgotten_Once_Their_Cookies_Have_Expired()
    {
        var (old, recent) = (Guid.NewGuid(), Guid.NewGuid());
        await factory.InDbAsync(async db =>
        {
            db.EndedSessions.AddRange(new EndedSession { Id = old, ForgetAt = DateTime.UtcNow.AddMinutes(-1) },
                new EndedSession { Id = recent, ForgetAt = DateTime.UtcNow.AddDays(1) });
            return await db.SaveChangesAsync();
        });
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<TokenLifetime>().CleanAsync();

        Assert.Null(await factory.InDbAsync(async db => await db.EndedSessions.FindAsync(old)));
        Assert.NotNull(await factory.InDbAsync(async db => await db.EndedSessions.FindAsync(recent)));
    }

    [Fact]
    public async Task An_Administrators_Token_Works_With_Tasks_But_Not_In_The_Administration()
    {
        var (admin, me) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(me.Id, UserRole.Admin, null);
        var token = (await (await admin.PostApiAsync("/api/auth/tokens", new CreateApiTokenRequest("Outlook")))
            .Content.ReadApiAsync<CreatedApiTokenResponse>())!.Token;
        var outlook = factory.CreateBearerClient(token);

        Assert.Equal(HttpStatusCode.OK, (await outlook.GetAsync("/api/tasks")).StatusCode);
        foreach (var path in new[] { "users", "integrations/email", "audit", "backups", "groups", "projects", "settings/tokens" })
        {
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/{path}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outlook.GetAsync($"/api/admin/{path}")).StatusCode);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Too_Many_Wrong_Passwords_Stop_The_Guessing_Of_One_Account_For_A_While()
    {
        var clock = new Clock();
        using var server = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Auth:FailedAttemptsPerAccount", "3");
            b.ConfigureServices(s => s.AddSingleton(new SignInGuard(
                Microsoft.Extensions.Options.Options.Create(new Taskel.Api.Directory.AuthOptions { FailedAttemptsPerAccount = 3 }), clock)));
        });
        var client = server.CreateClient();
        var (email, other) = (NewEmail(), NewEmail());
        (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, Password))).EnsureSuccessStatusCode();
        (await server.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest(other, Password))).EnsureSuccessStatusCode();
        async Task<HttpStatusCode> TryAsync(string address, string password) =>
            (await server.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest(address, password))).StatusCode;

        // The right password starts the count again.
        Assert.Equal(HttpStatusCode.Unauthorized, await TryAsync(email, "wrong-1"));
        Assert.Equal(HttpStatusCode.Unauthorized, await TryAsync(email, "wrong-2"));
        Assert.Equal(HttpStatusCode.OK, await TryAsync(email, Password));

        var unknown = NewEmail();
        foreach (var address in new[] { email, unknown })
        {
            for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.Unauthorized, await TryAsync(address, $"wrong-{i}"));
            // Whether or not the address has an account.
            Assert.Equal(HttpStatusCode.TooManyRequests, await TryAsync(address, "wrong-4"));
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, await TryAsync(email.ToUpperInvariant(), Password));
        // Nobody else is affected, nor whoever is signed in.
        Assert.Equal(HttpStatusCode.OK, await TryAsync(other, Password));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/tasks")).StatusCode);

        clock.Now += SignInGuard.Window;
        Assert.Equal(HttpStatusCode.OK, await TryAsync(email, Password));
    }

    [Theory]
    [InlineData("/api/users?search=%00")]
    [InlineData("/api/tasks/archive?search=a%00")]
    [InlineData("/api/team/archive?search=a%00")]
    public async Task A_Search_The_Database_Cannot_Take_Is_Refused(string path)
    {
        var (client, me) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(me.Id, UserRole.Manager, "Vânzări");

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("same-origin", "https://taskel.firma.example", true)]
    [InlineData("none", null, true)]
    [InlineData("same-site", "https://altceva.firma.example", false)]
    [InlineData("cross-site", "https://evil.example", false)]
    [InlineData("cross-site", "null", false)]
    // The interface served from another address, named in Cors:AllowedOrigins.
    [InlineData("cross-site", "http://localhost:5173", true)]
    // An old browser, or plain HTTP: only the origin says.
    [InlineData(null, "https://evil.example", false)]
    [InlineData(null, "null", false)]
    [InlineData(null, "http://localhost:8080", true)]
    [InlineData(null, "https://taskel.test.invalid", true)]
    // Not a browser.
    [InlineData(null, null, true)]
    public async Task A_Change_Asked_For_By_A_Page_Of_Another_Site_Is_Refused(string? site, string? origin, bool allowed)
    {
        var client = await factory.CreateAuthenticatedClientAsync();
        HttpRequestMessage From(HttpMethod method, string path)
        {
            var request = new HttpRequestMessage(method, path);
            if (site is not null) request.Headers.Add("Sec-Fetch-Site", site);
            if (origin is not null) request.Headers.Add("Origin", origin);
            return request;
        }

        // No body, so the browser would not ask first.
        var changed = await client.SendAsync(From(HttpMethod.Post, $"/api/tasks/{Guid.NewGuid()}/claim"));

        Assert.Equal(allowed ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden, changed.StatusCode);
        // Reading changes nothing, and the page cannot see the answer.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(From(HttpMethod.Get, "/api/tasks"))).StatusCode);
    }
}
