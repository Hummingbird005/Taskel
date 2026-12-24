using System.Net;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>Department and group names that contain what LIKE treats as a wildcard or an escape.</summary>
[Collection(ApiCollection.Name)]
public class WildcardNameTests(TaskelApiFactory factory)
{
    [Theory]
    [InlineData("R_D")]
    [InlineData("Top 10%")]
    [InlineData(@"Nord\Sud")]
    public async Task Such_A_Department_Finds_Its_People_And_Only_Them(string name)
    {
        var department = $"{name} {Guid.NewGuid():N}"[..30];
        var (manager, boss) = await factory.CreateUserAsync();
        var (_, member) = await factory.CreateUserAsync();
        var (_, other) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(boss.Id, UserRole.Manager, department);
        await factory.SetRoleAsync(member.Id, UserRole.User, department.ToUpperInvariant());
        // What the name would match if its characters were wildcards.
        await factory.SetRoleAsync(other.Id, UserRole.User, department.Replace('_', 'x').Replace("%", "0%").Replace(@"\", ""));

        var team = (await manager.GetApiAsync<TeamResponse>("/api/team"))!;
        Assert.Equal(new[] { boss.Id, member.Id }.Order(), team.Members.Select(m => m.User.Id).Order());
        var calendar = (await manager.GetApiAsync<TeamCalendarResponse>("/api/team/calendar?from=2026-01-01&to=2026-01-07"))!;
        Assert.Equal(2, calendar.Members.Count);

        // A manager's group takes the people of the department.
        var group = $"{name} {Guid.NewGuid():N}";
        Assert.Equal(HttpStatusCode.OK, (await manager.PostApiAsync("/api/groups", new SaveGroupRequest(group, [member.Id]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostApiAsync("/api/groups", new SaveGroupRequest(group + "2", [other.Id]))).StatusCode);
        // And its name is taken, in any case.
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostApiAsync("/api/groups", new SaveGroupRequest(group.ToUpperInvariant(), []))).StatusCode);
    }
}
