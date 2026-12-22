using System.Net;
using System.Net.Http.Json;
using Taskel.Api.Controllers;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

[Collection(ApiCollection.Name)]
public class UserSearchTests(TaskelApiFactory factory)
{
    private static string Url(string search) => $"/api/users?search={Uri.EscapeDataString(search)}";

    [Fact]
    public async Task Search_Matches_Name_Or_Email_Ignoring_Case_And_Diacritics()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (client, _) = await factory.CreateUserAsync();
        var (_, stefan) = await factory.CreateUserAsync();
        var (_, other) = await factory.CreateUserAsync();
        await factory.SetDisplayNameAsync(stefan.Id, $"Ștefan Țăranu {tag}");
        await factory.SetDisplayNameAsync(other.Id, $"Ana Popescu {tag}");

        var plain = (await client.GetFromJsonAsync<List<UserSummary>>(Url($"stefan taranu {tag}")))!;
        Assert.Equal([stefan.Id], plain.Select(u => u.Id));

        var upper = (await client.GetFromJsonAsync<List<UserSummary>>(Url($"ȘTEFAN ȚĂRANU {tag}")))!;
        Assert.Equal([stefan.Id], upper.Select(u => u.Id));

        var byEmail = (await client.GetFromJsonAsync<List<UserSummary>>(Url(other.Email.ToUpperInvariant())))!;
        Assert.Equal([other.Id], byEmail.Select(u => u.Id));

        // Both share the tag; a name that starts with the text comes first.
        var both = (await client.GetFromJsonAsync<List<UserSummary>>(Url(tag)))!;
        Assert.Equal(2, both.Count);
        var ana = (await client.GetFromJsonAsync<List<UserSummary>>(Url("ana popescu " + tag)))!;
        Assert.Equal(other.Id, Assert.Single(ana).Id);
    }

    [Fact]
    public async Task Search_Is_Limited_Treats_Wildcards_As_Text_And_Needs_Sign_In()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (client, _) = await factory.CreateUserAsync();
        for (var i = 0; i < UsersController.SearchLimit + 3; i++)
        {
            var (_, user) = await factory.CreateUserAsync();
            await factory.SetDisplayNameAsync(user.Id, $"Coleg {i:00} {tag}");
        }

        var page = (await client.GetFromJsonAsync<List<UserSummary>>(Url(tag)))!;
        Assert.Equal(UsersController.SearchLimit, page.Count);
        Assert.Equal($"Coleg 00 {tag}", page[0].DisplayName);

        Assert.Empty((await client.GetFromJsonAsync<List<UserSummary>>(Url($"Coleg _0 {tag}")))!);
        Assert.Empty((await client.GetFromJsonAsync<List<UserSummary>>(Url("%")))!);
        Assert.Empty((await client.GetFromJsonAsync<List<UserSummary>>(Url("   ")))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url(new string('a', 101)))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url(tag))).StatusCode);
    }
}
