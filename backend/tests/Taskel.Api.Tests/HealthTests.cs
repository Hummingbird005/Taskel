using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Data;

namespace Taskel.Api.Tests;

/// <summary>With a database of its own, since a test leaves it without its last migration for a while.</summary>
public class HealthApiFactory : TaskelApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_health");
}

public class HealthTests(HealthApiFactory factory) : IClassFixture<HealthApiFactory>
{
    private const string Health = "/api/health";
    private const string Live = "/api/health/live";

    private static async Task<(HttpStatusCode Status, string Body)> AskAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private WebApplicationFactory<Program> WithConnection(string connection) =>
        factory.WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Taskel", connection));

    [Fact]
    public async Task A_Server_That_Works_Says_So_To_Anyone()
    {
        var client = factory.CreateClient();
        Assert.Equal((HttpStatusCode.OK, """{"status":"ok"}"""), await AskAsync(client, Health));
        Assert.Equal((HttpStatusCode.OK, """{"status":"ok"}"""), await AskAsync(client, Live));
        // As "curl -I" and some monitoring tools ask.
        var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, Health));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.True(head.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task A_Database_That_Is_Down_Is_Reported_Without_Details()
    {
        await using var down = WithConnection("Host=127.0.0.1;Port=1;Database=secret_db;Username=secret_user;Password=secret");
        var client = down.CreateClient();
        Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"status":"unavailable","problem":"database"}"""),
            await AskAsync(client, Health));
        // The process itself is well: restarting it would not help.
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, Live)).Status);
    }

    [Fact]
    public async Task Someone_Signed_In_Gets_The_Same_Answer_When_The_Database_Is_Down()
    {
        var (_, token) = await factory.CreateTokenClientAsync((await factory.CreateUserAsync()).Client);
        await using var down = WithConnection("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x");
        var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.Token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await AskAsync(client, Health)).Status);
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(client, Live)).Status);
    }

    [Fact]
    public async Task A_Database_That_Does_Not_Answer_Is_Not_Waited_For()
    {
        // Accepts the connection and then says nothing. Without the limit, connecting takes 9 seconds.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        await using var hung = WithConnection($"Host=127.0.0.1;Port={port};Database=x;Username=x;Password=x;Timeout=9");
        var client = hung.CreateClient();
        var watch = Stopwatch.StartNew();
        Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"status":"unavailable","problem":"database"}"""),
            await AskAsync(client, Health));
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 8);
    }

    [Fact]
    public async Task A_Database_That_Was_Not_Updated_Is_Reported()
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<TaskelDbContext>().Database;
        var migrator = database.GetService<IMigrator>();
        await migrator.MigrateAsync(database.GetMigrations().SkipLast(1).Last());
        try
        {
            Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"status":"unavailable","problem":"migrations"}"""),
                await AskAsync(factory.CreateClient(), Health));
        }
        finally
        {
            await migrator.MigrateAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(factory.CreateClient(), Health)).Status);
    }
}
