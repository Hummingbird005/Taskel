using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>A project's documents (idea e).</summary>
[Collection(ApiCollection.Name)]
public class ProjectFileTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid projectId, string text, string fileName = "brief.pdf")
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return client.PostAsync($"/api/projects/{projectId}/files", new MultipartFormDataContent { { file, "file", fileName } });
    }

    [Fact]
    public async Task The_Projects_People_Share_Files_And_Only_The_Adder_Or_The_Lead_Removes_Them()
    {
        var sales = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, sales);
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (dan, danUser) = await CreateAsync(UserRole.User, sales);
        var (salesManager, _) = await CreateAsync(UserRole.Manager, sales);
        var (outsider, _) = await CreateAsync(UserRole.User, NewDepartment());
        // The lead is someone else, so the sales manager sees the project only through their department.
        var created = await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Fișiere {Guid.NewGuid():N}"[..20], null, leadUser.Id, null, null, [anaUser.Id, danUser.Id], []));
        var project = (await created.Content.ReadApiAsync<ProjectDetail>())!;

        var uploaded = await UploadAsync(ana, project.Id, "caiet de sarcini", "caiet de sarcini.pdf");
        Assert.Equal(HttpStatusCode.Created, uploaded.StatusCode);
        var file = (await uploaded.Content.ReadApiAsync<ProjectFileResponse>())!;
        Assert.Equal("caiet de sarcini.pdf", file.FileName);
        Assert.True(file.CanDelete);

        // Everyone in it reads it; a manager of the department too, without adding; nobody else.
        var forDan = (await dan.GetApiAsync<ProjectFilesResponse>($"/api/projects/{project.Id}/files"))!;
        Assert.True(forDan.CanAdd);
        Assert.False(Assert.Single(forDan.Files).CanDelete);
        var download = await dan.GetAsync($"/api/projects/{project.Id}/files/{file.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("caiet de sarcini", await download.Content.ReadAsStringAsync());

        var forManager = (await salesManager.GetApiAsync<ProjectFilesResponse>($"/api/projects/{project.Id}/files"))!;
        Assert.False(forManager.CanAdd);
        Assert.Single(forManager.Files);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(salesManager, project.Id, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}/files")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}/files/{file.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(outsider, project.Id, "x")).StatusCode);

        // Another member cannot remove it; the lead can. A closed project keeps its files and takes no changes.
        Assert.Equal(HttpStatusCode.Forbidden, (await dan.DeleteAsync($"/api/projects/{project.Id}/files/{file.Id}")).StatusCode);
        var second = (await (await UploadAsync(dan, project.Id, "prezentare", "prezentare.pdf")).Content.ReadApiAsync<ProjectFileResponse>())!;
        Assert.Equal(HttpStatusCode.NoContent, (await lead.DeleteAsync($"/api/projects/{project.Id}/files/{second.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await lead.PostApiAsync($"/api/projects/{project.Id}/close", new { })).StatusCode);
        var closed = (await ana.GetApiAsync<ProjectFilesResponse>($"/api/projects/{project.Id}/files"))!;
        Assert.False(closed.CanAdd);
        Assert.False(Assert.Single(closed.Files).CanDelete);
        Assert.Equal(HttpStatusCode.Conflict, (await UploadAsync(ana, project.Id, "x")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await ana.DeleteAsync($"/api/projects/{project.Id}/files/{file.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ana.GetAsync($"/api/projects/{project.Id}/files/{file.Id}")).StatusCode);

        // Deleting the project takes its files with it.
        Assert.Equal(HttpStatusCode.NoContent, (await lead.DeleteAsync($"/api/projects/{project.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"/api/projects/{project.Id}/files/{file.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_Project_File_Is_Refused_When_Too_Large_Or_Empty()
    {
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, NewDepartment());
        var created = await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Limite {Guid.NewGuid():N}"[..20], null, leadUser.Id, null, null, [], []));
        var project = (await created.Content.ReadApiAsync<ProjectDetail>())!;
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(lead, project.Id, "")).StatusCode);
        var limits = (await lead.GetApiAsync<AttachmentLimitsResponse>("/api/attachments/limits"))!;
        var big = new ByteArrayContent(new byte[limits.MaxFileSizeBytes + 1]);
        big.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var response = await lead.PostAsync($"/api/projects/{project.Id}/files", new MultipartFormDataContent { { big, "file", "mare.pdf" } });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }
}
