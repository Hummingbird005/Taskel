using System.IO.Compression;
using System.Net;
using System.Text;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

/// <summary>A project's report as Excel and CSV.</summary>
[Collection(ApiCollection.Name)]
public class ProjectExportTests(TaskelApiFactory factory)
{
    private static string NewDepartment() => $"Dept {Guid.NewGuid():N}"[..20];
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<(HttpClient Client, UserResponse User)> CreateAsync(UserRole role, string? department)
    {
        var created = await factory.CreateUserAsync();
        await factory.SetRoleAsync(created.User.Id, role, department);
        return created;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient client, string title, Guid projectId, Guid? assigneeId = null,
        Guid? milestoneId = null, DateOnly? due = null)
    {
        var response = await client.PostApiAsync("/api/tasks",
            new CreateTaskRequest(title, null, DueDate: due, AssigneeId: assigneeId, ProjectId: projectId, MilestoneId: milestoneId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static string Entry(ZipArchive zip, string path)
    {
        using var reader = new StreamReader(zip.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }

    [Fact]
    public async Task The_Report_Has_Every_Task_And_The_Milestones_As_Far_As_The_Caller_Sees_Them()
    {
        var sales = NewDepartment();
        var support = NewDepartment();
        var (lead, leadUser) = await CreateAsync(UserRole.Manager, sales);
        var (supportManager, _) = await CreateAsync(UserRole.Manager, support);
        var (outsider, _) = await CreateAsync(UserRole.Manager, NewDepartment());
        var (ana, anaUser) = await CreateAsync(UserRole.User, sales);
        var (_, danUser) = await CreateAsync(UserRole.User, support);
        var created = await lead.PostApiAsync("/api/projects",
            new SaveProjectRequest($"Ofertă/2027: {Guid.NewGuid():N}"[..24], null, leadUser.Id, null, null, [anaUser.Id, danUser.Id], []));
        var project = (await created.Content.ReadApiAsync<ProjectDetail>())!;
        var withMilestone = await lead.PostApiAsync($"/api/projects/{project.Id}/milestones", new SaveMilestoneRequest("Analiză", Today.AddDays(-1)));
        var milestone = (await withMilestone.Content.ReadApiAsync<ProjectDetail>())!.Milestones![0];

        await CreateTaskAsync(lead, "=HYPERLINK(\"x\")", project.Id, anaUser.Id, milestone.Id, Today.AddDays(-2));
        var done = await CreateTaskAsync(lead, "Gata; cu punct și virgulă", project.Id, anaUser.Id, milestone.Id);
        Assert.Equal(HttpStatusCode.OK, (await ana.PostApiAsync($"/api/tasks/{done.Id}/complete", new { response = "Trimis" })).StatusCode);
        await CreateTaskAsync(lead, "Pentru Dan", project.Id, danUser.Id);

        // Excel: two sheets, every cell text, the header first; the milestone counts as numbers.
        var xlsx = await lead.GetAsync($"/api/projects/{project.Id}/export");
        Assert.Equal(HttpStatusCode.OK, xlsx.StatusCode);
        Assert.Equal(Spreadsheet.XlsxType, xlsx.Content.Headers.ContentType!.MediaType);
        Assert.EndsWith(".xlsx", xlsx.Content.Headers.ContentDisposition!.FileNameStar ?? xlsx.Content.Headers.ContentDisposition.FileName);
        using (var zip = new ZipArchive(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync())))
        {
            Assert.Contains("name=\"Task-uri\"", Entry(zip, "xl/workbook.xml"));
            Assert.Contains("name=\"Etape\"", Entry(zip, "xl/workbook.xml"));
            var tasks = Entry(zip, "xl/worksheets/sheet1.xml");
            Assert.Contains("Responsabil", tasks);
            Assert.Contains("=HYPERLINK(&quot;x&quot;)", tasks);
            Assert.DoesNotContain("<f>", tasks);
            Assert.Contains("Pentru Dan", tasks);
            Assert.Contains("Trimis", tasks);
            var milestones = Entry(zip, "xl/worksheets/sheet2.xml");
            Assert.Contains("Întârziată", milestones);
            Assert.Contains("<v>50</v>", milestones);
        }

        // CSV: BOM, ";" between cells, formulas defused, quotes where needed; the other department's manager sees only
        // their part.
        var csv = await supportManager.GetAsync($"/api/projects/{project.Id}/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var text = Encoding.UTF8.GetString(bytes[3..]);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("Titlu;Etapă;Stare;Responsabil", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Pentru Dan;", lines[1]);

        var all = Encoding.UTF8.GetString((await (await lead.GetAsync($"/api/projects/{project.Id}/export?format=csv")).Content.ReadAsByteArrayAsync())[3..]);
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", all);
        Assert.Contains("\"Gata; cu punct și virgulă\"", all);
        Assert.Contains("Finalizat", all);

        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{project.Id}/export")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await lead.GetAsync($"/api/projects/{project.Id}/export?format=pdf")).StatusCode);
    }

    [Fact]
    public void The_File_Name_Is_Safe()
    {
        Assert.Equal("Ofertă-2027-Nord-2026-12-23.xlsx", ProjectReport.FileName("Ofertă/2027: Nord", new DateOnly(2026, 12, 23), "xlsx"));
        Assert.Equal("proiect-2026-12-23.csv", ProjectReport.FileName("///", new DateOnly(2026, 12, 23), "csv"));
    }
}
