using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Audit;
using Taskel.Api.Controllers;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Tests;

public class AuditPageApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_audit_page");
}

/// <summary>Reading the audit log: who may, the filters, the pages and the export.</summary>
public class AuditPageTests(AuditPageApiFactory factory) : IClassFixture<AuditPageApiFactory>
{
    private const string Url = "/api/admin/audit";

    /// <summary>Entries written directly, with a mark of their own to find them by.</summary>
    private Task WriteAsync(params AuditEntry[] entries) => factory.InDbAsync(async db =>
    {
        foreach (var entry in entries)
        {
            db.AuditEntries.Add(entry);
            // One save each, so the ids follow the order given.
            await db.SaveChangesAsync();
        }
        return 0;
    });

    private static AuditEntry Entry(string mark, DateTime? at = null, string action = AuditActions.SignIn,
        AuditResult result = AuditResult.Succeeded, string? changes = null) => new()
    {
        At = at ?? DateTime.UtcNow, Actor = AuditActor.System, Action = action, Result = result, TargetName = mark, Changes = changes
    };

    private static string Mark() => $"m{Guid.NewGuid():N}";

    private static async Task<AuditPageResponse> ListAsync(HttpClient admin, string query) =>
        (await admin.GetApiAsync<AuditPageResponse>($"{Url}?{query}"))!;

    [Theory]
    [InlineData("")]
    [InlineData("/options")]
    [InlineData("/export")]
    public async Task Only_Administrators_Read_The_Log(string path)
    {
        var (manager, user) = await factory.CreateUserAsync();
        await factory.SetRoleAsync(user.Id, UserRole.Manager, "Vânzări");

        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(Url + path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Url + path)).StatusCode);
        var (admin, _) = await factory.CreateAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Url + path)).StatusCode);
    }

    [Fact]
    public async Task An_Entry_Is_Told_In_The_Words_Of_The_Interface()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var (_, user) = await factory.CreateUserAsync();
        await admin.PutApiAsync($"/api/admin/users/{user.Id}", new UpdateUserRequest(UserRole.Manager, "Ofertare", true));

        var entry = (await ListAsync(admin, $"person={user.Id}&action=account.updated")).Entries.Single();

        Assert.Equal(("Cont modificat", "Reușit", user.Email), (entry.ActionText, entry.ResultText, entry.Target));
        Assert.Equal(
            [new("Rol", "Utilizator", "Manager", null), new("Departament", null, "Ofertare", null), new("Rolul Proiecte", "Nu", "Da", null)],
            entry.Changes);
    }

    [Fact]
    public async Task A_Person_Finds_What_They_Did_And_What_Was_Done_To_Them()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var (_, user) = await factory.CreateUserAsync();
        await admin.PutApiAsync($"/api/admin/users/{user.Id}", new UpdateUserRequest(UserRole.User, "Marketing"));

        var ofUser = await ListAsync(admin, $"person={user.Id}");
        var ofAdmin = await ListAsync(admin, $"person={adminUser.Id}");

        Assert.Equal(3, ofUser.Total); // created, signed in, changed
        Assert.Contains(ofAdmin.Entries, e => e.Action == AuditActions.AccountUpdated && e.Target == user.Email);
    }

    [Fact]
    public async Task Result_And_Action_Narrow_The_List()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var mark = Mark();
        await WriteAsync(Entry(mark), Entry(mark, result: AuditResult.Failed), Entry(mark, result: AuditResult.Refused),
            Entry(mark, action: AuditActions.SignOut));

        Assert.Equal(2, (await ListAsync(admin, $"search={mark}&result=unsuccessful")).Total);
        Assert.Equal(2, (await ListAsync(admin, $"search={mark}&result=succeeded")).Total);
        Assert.Equal(1, (await ListAsync(admin, $"search={mark}&action=sign-out")).Total);
    }

    [Fact]
    public async Task Days_Are_Those_Of_The_Readers_Time_Zone()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var mark = Mark();
        // In Bucharest (UTC+2 in winter, UTC+3 in summer) these are 00:30 on the 10th, 23:30 on the 10th, and 00:30 on 10 July.
        await WriteAsync(
            Entry(mark, new DateTime(2026, 1, 9, 22, 30, 0, DateTimeKind.Utc)),
            Entry(mark, new DateTime(2026, 1, 10, 21, 30, 0, DateTimeKind.Utc)),
            Entry(mark, new DateTime(2026, 7, 9, 21, 30, 0, DateTimeKind.Utc)));

        Assert.Equal(2, (await ListAsync(admin, $"search={mark}&from=2026-01-10&to=2026-01-10&timeZone=Europe/Bucharest")).Total);
        Assert.Equal(1, (await ListAsync(admin, $"search={mark}&from=2026-01-10&to=2026-01-10")).Total);
        Assert.Equal(1, (await ListAsync(admin, $"search={mark}&from=2026-07-10&timeZone=Europe/Bucharest")).Total);
        Assert.Equal(3, (await ListAsync(admin, $"search={mark}&from=0001-01-01&to=9999-12-31&timeZone=Europe/Bucharest")).Total);
    }

    [Fact]
    public async Task Search_Looks_In_Names_Values_And_Addresses_But_Not_Across_Them()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var mark = Mark();
        await WriteAsync(
            Entry(mark + " Ștefan", changes: """[{"field":"department","from":"Vânzări","to":"100%_x"}]"""),
            new AuditEntry { Action = AuditActions.SignOut, Actor = AuditActor.Person, ActorName = mark, IpAddress = "203.0.113.77" });

        async Task<int?> Found(string text) => (await ListAsync(admin, $"search={Uri.EscapeDataString(text)}")).Total;
        Assert.Equal(1, await Found($"{mark} STEFAN"));
        Assert.Equal(1, await Found("203.0.113.77"));
        Assert.True(await Found("vanzari") >= 1);
        Assert.Equal(1, await Found("100%_x"));
        Assert.Equal(0, await Found("100_%x"));
        // The name of a field is not a value.
        Assert.Equal(0, await Found("\"field\""));
    }

    [Fact]
    public async Task Pages_Follow_Each_Other_Without_Gaps_Or_Repeats()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var mark = Mark();
        await WriteAsync(Enumerable.Range(0, AuditController.PageSize + 3).Select(_ => Entry(mark)).ToArray());

        var first = await ListAsync(admin, $"search={mark}");
        // Something new arriving in between does not shift the next page.
        await WriteAsync(Entry(mark));
        var second = await ListAsync(admin, $"search={mark}&before={first.Next}");

        Assert.Equal((AuditController.PageSize, (int?)AuditController.PageSize + 3), (first.Entries.Count, first.Total));
        Assert.Equal((3, (long?)null, (int?)null), (second.Entries.Count, second.Next, second.Total));
        var ids = first.Entries.Concat(second.Entries).Select(e => e.Id).ToList();
        Assert.Equal(ids.OrderDescending().Distinct(), ids);
    }

    [Theory]
    [InlineData("action=nothing")]
    [InlineData("result=maybe")]
    [InlineData("timeZone=Mars/Olympus")]
    [InlineData("from=yesterday")]
    [InlineData("person=me")]
    public async Task Unknown_Filters_Are_Refused(string query)
    {
        var (admin, _) = await factory.CreateAdminAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Url}?{query}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Url}/export?{query}")).StatusCode);
    }

    [Fact]
    public async Task An_Export_Holds_What_Matches_And_Is_Itself_Recorded()
    {
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var mark = Mark();
        await WriteAsync(
            Entry("=" + mark, new DateTime(2026, 7, 9, 21, 30, 5, DateTimeKind.Utc), AuditActions.AccountUpdated,
                changes: """[{"field":"department","from":"Vânzări","to":"Marketing"},{"field":"smtp.password","secret":"changed"}]"""),
            Entry("other"));

        var csv = await admin.GetAsync($"{Url}/export?format=csv&search={mark}&timeZone=Europe/Bucharest");
        var lines = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var xlsx = await admin.GetAsync($"{Url}/export?search={mark}");

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Data și ora (Europe/Bucharest);Persoană;", lines[0]);
        Assert.Equal($"10.07.2026 00:30:05;Sistem;Cont modificat;Reușit;;;'={mark};\"Departament: Vânzări → Marketing; Parolă: schimbat\";", lines[1]);
        Assert.Equal(Spreadsheet.XlsxType, xlsx.Content.Headers.ContentType!.MediaType);
        using (var zip = new ZipArchive(new MemoryStream(await xlsx.Content.ReadAsByteArrayAsync())))
        using (var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()))
            Assert.Contains(mark, await sheet.ReadToEndAsync());

        var recorded = (await ListAsync(admin, $"person={adminUser.Id}&action=audit.exported")).Entries;
        Assert.Equal(2, recorded.Count);
        Assert.Equal([new("Format", null, "csv", null), new("Rânduri", null, "1", null), new("Căutare", null, mark, null)], recorded[1].Changes);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Url}/export?format=pdf")).StatusCode);
    }

    [Fact]
    public async Task Every_Action_Has_Its_Words_And_The_Filters_Offer_Everyone()
    {
        var actions = typeof(AuditActions).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.All(actions, action => Assert.True(AuditText.IsAction(action), action));

        var (admin, adminUser) = await factory.CreateAdminAsync();
        var options = (await admin.GetApiAsync<AuditOptionsResponse>($"{Url}/options"))!;
        Assert.Equal(actions.Order(), options.Actions.SelectMany(g => g.Actions).Select(a => a.Action).Order());
        Assert.Contains(options.People, p => p.Id == adminUser.Id);
    }

    [Fact]
    public void Every_Setting_Has_Its_Words()
    {
        // Every field of the three integrations, as the log names them.
        var fields = SettingsDiff.Fields(new Taskel.Api.Integrations.EmailSettings())
            .Concat(SettingsDiff.Fields(new Taskel.Api.Directory.DirectoryOptions()))
            .Concat(SettingsDiff.Fields(new Taskel.Api.Keycloak.KeycloakOptions()));

        Assert.All(fields, field => Assert.NotEqual(field, AuditText.Field(field)));
    }
}
