using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Taskel.Api.Audit;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

public class AuditActivityApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_audit_activity");
}

/// <summary>What the audit log records of files, projects, groups and tasks, and how long it keeps it.</summary>
public class AuditActivityTests(AuditActivityApiFactory factory) : IClassFixture<AuditActivityApiFactory>
{
    private const string Title = "Titlu-care-nu-ajunge-in-jurnal";

    private async Task<List<AuditEntry>> RecordedAsync(Func<Task> action)
    {
        var last = await factory.InDbAsync(db => db.AuditEntries.MaxAsync(e => (long?)e.Id)) ?? 0;
        await action();
        return await factory.InDbAsync(db => db.AuditEntries.AsNoTracking().Where(e => e.Id > last).OrderBy(e => e.Id).ToListAsync());
    }

    private static IReadOnlyList<AuditChange> Changes(AuditEntry entry) => AuditTrail.ReadChanges(entry.Changes);
    private static AuditChange? Change(AuditEntry entry, string field) => Changes(entry).SingleOrDefault(c => c.Field == field);

    private async Task<(HttpClient Client, UserResponse User)> PersonAsync(UserRole role = UserRole.User, string? department = null)
    {
        var person = await factory.CreateUserAsync();
        await factory.SetRoleAsync(person.User.Id, role, department);
        return person;
    }

    private static async Task<TaskResponse> TaskAsync(HttpClient client, Guid? assigneeId = null)
    {
        var response = await client.PostApiAsync("/api/tasks", new CreateTaskRequest(Title, "Descriere-secreta", AssigneeId: assigneeId));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadApiAsync<TaskResponse>())!;
    }

    private static async Task<T> UploadAsync<T>(HttpClient client, string url, string name)
    {
        // A one-pixel picture, so it can also be shown.
        var file = new ByteArrayContent(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var response = await client.PostAsync(url, new MultipartFormDataContent { { file, "file", name } });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadApiAsync<T>())!;
    }

    private static SaveProjectRequest ProjectForm(string name, string? description = null, Guid? lead = null, Guid[]? members = null, Guid[]? groups = null) =>
        new(name, description, lead, null, null, [.. members ?? []], [.. groups ?? []]);

    private static async Task<ProjectDetail> ProjectAsync(HttpClient client, SaveProjectRequest form)
    {
        var response = await client.PostApiAsync("/api/projects", form);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadApiAsync<ProjectDetail>())!;
    }

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}";

    // ---- Files ----

    [Fact]
    public async Task Everything_Done_With_A_Tasks_File_Is_Recorded_By_Who_Did_It()
    {
        var (owner, ownerUser) = await PersonAsync(department: Unique("D")[..20]);
        var department = await factory.InDbAsync(db => db.Users.Where(u => u.Id == ownerUser.Id).Select(u => u.Department).SingleAsync());
        var (manager, managerUser) = await PersonAsync(UserRole.Manager, department);
        var (stranger, _) = await PersonAsync();
        var task = await TaskAsync(owner);

        var log = await RecordedAsync(async () =>
        {
            var file = await UploadAsync<AttachmentResponse>(owner, $"/api/tasks/{task.Id}/attachments", "poza.png");
            var url = $"/api/tasks/{task.Id}/attachments/{file.Id}";
            Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url + "?view=true")).StatusCode);
            Assert.Equal(HttpStatusCode.OK,
                (await manager.GetAsync($"/api/team/members/{ownerUser.Id}/tasks/{task.Id}/attachments/{file.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync(url)).StatusCode);
        });

        Assert.Equal([AuditActions.FileAdded, AuditActions.FileDownloaded, AuditActions.FileOpened, AuditActions.FileDownloaded, AuditActions.FileDeleted],
            log.Select(e => e.Action));
        Assert.Equal([ownerUser.Id, ownerUser.Id, ownerUser.Id, managerUser.Id, ownerUser.Id], log.Select(e => e.ActorId!.Value));
        Assert.All(log, e =>
        {
            Assert.Equal((AuditTargets.File, "poza.png"), (e.TargetType, e.TargetName));
            Assert.Equal([new AuditChange("fileOfTask", To: ownerUser.Email)], Changes(e));
        });
    }

    [Fact]
    public async Task A_File_Shown_In_Pieces_Is_Opened_Once()
    {
        var (owner, _) = await PersonAsync();
        var task = await TaskAsync(owner);
        var file = await UploadAsync<AttachmentResponse>(owner, $"/api/tasks/{task.Id}/attachments", "poza.png");

        var log = await RecordedAsync(async () =>
        {
            foreach (var from in new[] { 10, 20, 0 })
            {
                var request = new HttpRequestMessage(HttpMethod.Get, $"/api/tasks/{task.Id}/attachments/{file.Id}?view=true");
                request.Headers.Range = new RangeHeaderValue(from, from + 5);
                Assert.Equal(HttpStatusCode.PartialContent, (await owner.SendAsync(request)).StatusCode);
            }
        });

        // Also when the first piece asked for is not the beginning.
        Assert.Equal(AuditActions.FileOpened, Assert.Single(log).Action);
    }

    // ---- Projects ----

    /// <summary>An administrator with the Proiecte role, which being one does not bring.</summary>
    private async Task<(HttpClient Client, UserResponse User)> ProjectAdminAsync()
    {
        var admin = await factory.CreateAdminAsync();
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == admin.User.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.CanManageProjects, true)));
        return admin;
    }

    [Fact]
    public async Task A_Projects_Life_Is_Recorded_Without_Its_Description()
    {
        var (admin, adminUser) = await ProjectAdminAsync();
        var (_, ana) = await PersonAsync();
        var (_, dan) = await PersonAsync();
        var group = (await (await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest(Unique("G"), [dan.Id]))).Content.ReadApiAsync<GroupDetail>())!;
        var name = Unique("Lansare");

        var log = await RecordedAsync(async () =>
        {
            var project = await ProjectAsync(admin, ProjectForm(name, "Descriere-secreta", members: [ana.Id]));
            var url = $"/api/projects/{project.Id}";
            // Nothing changes: nothing to record.
            (await admin.PutApiAsync(url, ProjectForm(name, "Descriere-secreta", adminUser.Id, [ana.Id]))).EnsureSuccessStatusCode();
            (await admin.PutApiAsync(url, ProjectForm(name + "2", "Alta", ana.Id, [], [group.Id]))).EnsureSuccessStatusCode();
            var file = await UploadAsync<ProjectFileResponse>(admin, $"{url}/files", "contract.png");
            (await admin.GetAsync($"{url}/files/{file.Id}")).EnsureSuccessStatusCode();
            (await admin.GetAsync($"{url}/export?format=csv")).EnsureSuccessStatusCode();
            (await admin.PostAsync($"{url}/close", null)).EnsureSuccessStatusCode();
            (await admin.PostAsync($"{url}/reopen", null)).EnsureSuccessStatusCode();
            (await admin.DeleteAsync(url)).EnsureSuccessStatusCode();
        });

        Assert.Equal(
            [
                AuditActions.ProjectCreated, AuditActions.ProjectUpdated, AuditActions.FileAdded, AuditActions.FileDownloaded,
                AuditActions.ProjectExported, AuditActions.ProjectClosed, AuditActions.ProjectReopened, AuditActions.ProjectDeleted
            ],
            log.Select(e => e.Action));
        Assert.All(log, e => Assert.Equal(adminUser.Id, e.ActorId));
        Assert.Equal([new AuditChange("lead", null, adminUser.Email), new AuditChange("members", To: ana.Email)], Changes(log[0]));
        Assert.Equal(
            [
                new AuditChange("name", name, name + "2"), new AuditChange("lead", adminUser.Email, ana.Email),
                new AuditChange("description", Secret: "changed"), new AuditChange("membersRemoved", To: ana.Email),
                new AuditChange("groupsAdded", To: group.Name)
            ],
            Changes(log[1]));
        Assert.Equal(new AuditChange("fileOfProject", To: name + "2"), Assert.Single(Changes(log[2])));
        Assert.Equal([new AuditChange("format", To: "csv"), new AuditChange("rows", To: "0")], Changes(log[4]));
        Assert.Equal((name + "2", new AuditChange("files", To: "1")), (log[7].TargetName, Assert.Single(Changes(log[7]))));
    }

    [Fact]
    public async Task Replacing_A_Member_Is_One_Entry()
    {
        var (admin, _) = await ProjectAdminAsync();
        var (_, ana) = await PersonAsync();
        var (_, dan) = await PersonAsync();
        var project = await ProjectAsync(admin, ProjectForm(Unique("P"), members: [ana.Id]));

        var entry = Assert.Single(await RecordedAsync(async () =>
            (await admin.PostApiAsync($"/api/projects/{project.Id}/replace", new ReplaceMemberRequest(ana.Id, dan.Id))).EnsureSuccessStatusCode()));

        Assert.Equal((AuditActions.ProjectMemberReplaced, (Guid?)project.Id), (entry.Action, entry.TargetId));
        Assert.Equal([new AuditChange("member", ana.Email, dan.Email), new AuditChange("tasks", To: "0")], Changes(entry));
    }

    // ---- Groups ----

    [Fact]
    public async Task A_Groups_Life_Is_Recorded_With_Its_Members()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var (_, ana) = await PersonAsync();
        var (_, dan) = await PersonAsync();
        var name = Unique("Grup");

        var log = await RecordedAsync(async () =>
        {
            var group = (await (await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest(name, [ana.Id]))).Content.ReadApiAsync<GroupDetail>())!;
            (await admin.PutApiAsync($"/api/admin/groups/{group.Id}", new SaveGroupRequest(name, [ana.Id]))).EnsureSuccessStatusCode();
            (await admin.PutApiAsync($"/api/admin/groups/{group.Id}", new SaveGroupRequest(name + "2", [dan.Id]))).EnsureSuccessStatusCode();
            (await admin.DeleteAsync($"/api/admin/groups/{group.Id}")).EnsureSuccessStatusCode();
        });

        Assert.Equal([AuditActions.GroupCreated, AuditActions.GroupUpdated, AuditActions.GroupDeleted], log.Select(e => e.Action));
        Assert.Equal([new AuditChange("members", To: ana.Email)], Changes(log[0]));
        Assert.Equal([new AuditChange("name", name, name + "2"), new AuditChange("membersAdded", To: dan.Email), new AuditChange("membersRemoved", To: ana.Email)],
            Changes(log[1]));
        Assert.Equal(name + "2", log[2].TargetName);
    }

    [Fact]
    public async Task Whoever_Leaves_Is_Recorded_As_Out_Of_Their_Groups_And_Projects()
    {
        var (admin, adminUser) = await ProjectAdminAsync();
        var (_, ana) = await PersonAsync(department: "Vânzări");
        (await admin.PostApiAsync("/api/admin/groups", new SaveGroupRequest(Unique("G"), [ana.Id]))).EnsureSuccessStatusCode();
        var led = await ProjectAsync(admin, ProjectForm(Unique("P"), lead: ana.Id));
        var member = await ProjectAsync(admin, ProjectForm(Unique("P"), members: [ana.Id]));

        var log = await RecordedAsync(async () => (await admin.PostAsync($"/api/admin/users/{ana.Id}/leave", null)).EnsureSuccessStatusCode());

        Assert.All(log, e => Assert.Equal(adminUser.Id, e.ActorId));
        Assert.Contains(log, e => e.Action == AuditActions.AccountLeft);
        Assert.Equal([new AuditChange("membersRemoved", To: ana.Email)], Changes(log.Single(e => e.Action == AuditActions.GroupUpdated)));
        Assert.Equal([new AuditChange("lead", ana.Email)], Changes(log.Single(e => e.TargetId == led.Id)));
        Assert.Equal([new AuditChange("membersRemoved", To: ana.Email)], Changes(log.Single(e => e.TargetId == member.Id)));
    }

    [Fact]
    public void A_Long_List_Of_Names_Says_How_Many_More_There_Are()
    {
        var text = AuditTrail.List(Enumerable.Range(100, 300).Select(i => $"Persoana {i}"))!;

        Assert.True(text.Length <= 500);
        var shown = text.Split(", ").Length;
        Assert.EndsWith($" și încă {300 - shown}", text);
        Assert.Null(AuditTrail.List([]));
    }

    // ---- Tasks ----

    [Fact]
    public async Task Reassigning_And_Deleting_Tasks_Is_Recorded_Without_Their_Text()
    {
        var department = Unique("D")[..20];
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var (gone, goneUser) = await PersonAsync(department: department);
        var (staying, stayingUser) = await PersonAsync(department: department);
        var held = new[] { await TaskAsync(gone), await TaskAsync(gone) };
        var given = await TaskAsync(gone, stayingUser.Id);
        (await admin.PostAsync($"/api/admin/users/{goneUser.Id}/leave", null)).EnsureSuccessStatusCode();

        var log = await RecordedAsync(async () =>
        {
            (await admin.PostApiAsync("/api/admin/reassign", new ReassignRequest([held[0].Id, held[1].Id], stayingUser.Id, "Nota-secreta"))).EnsureSuccessStatusCode();
            (await admin.PostApiAsync("/api/admin/reassign/creator", new CreatorRequest([given.Id], stayingUser.Id, null))).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.NoContent, (await staying.DeleteAsync($"/api/tasks/{held[0].Id}")).StatusCode);
        });

        Assert.Equal([AuditActions.TasksReassigned, AuditActions.TaskCreatorChanged, AuditActions.TaskDeleted], log.Select(e => e.Action));
        Assert.Equal([adminUser.Id, adminUser.Id, stayingUser.Id], log.Select(e => e.ActorId!.Value));
        Assert.Equal((stayingUser.Id, stayingUser.Email), (log[0].TargetId!.Value, log[0].TargetName));
        Assert.Equal([new AuditChange("tasks", To: "2"), new AuditChange("takenFrom", To: goneUser.Email), new AuditChange("department", To: department)],
            Changes(log[0]));
        Assert.Equal(new AuditChange("tasks", To: "1"), Change(log[1], "tasks"));
        Assert.Equal((held[0].Id, (string?)null, stayingUser.Email), (log[2].TargetId!.Value, log[2].TargetName, Change(log[2], "creator")!.To));

        var everything = string.Join("\n", await factory.InDbAsync(db =>
            db.Database.SqlQueryRaw<string>("SELECT to_jsonb(a)::text AS \"Value\" FROM audit_log a").ToListAsync()));
        Assert.All([Title, "Descriere-secreta", "Nota-secreta"], text => Assert.DoesNotContain(text, everything));
    }

    // ---- How long it is kept ----

    [Fact]
    public async Task Old_Entries_Are_Deleted_After_The_Period_Chosen_Or_Never()
    {
        const string url = "/api/admin/settings/audit";
        var (admin, adminUser) = await factory.CreateAdminAsync();
        var now = DateTime.UtcNow;
        var mark = Unique("vechi");

        async Task<List<int>> KeptAsync() => (await factory.InDbAsync(db => db.AuditEntries.Where(e => e.TargetName == mark).Select(e => e.Reason).ToListAsync()))
            .Select(r => int.Parse(r!)).Order().ToList();
        async Task<int> CleanAsync()
        {
            using var scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AuditRetention>().CleanAsync(now);
        }
        await factory.InDbAsync(async db =>
        {
            foreach (var months in new[] { 1, 11, 13, 40 })
                db.AuditEntries.Add(new AuditEntry { At = now.AddMonths(-months), Action = AuditActions.SignOut, TargetName = mark, Reason = months.ToString() });
            return await db.SaveChangesAsync();
        });

        // Never: the entries stay, whatever their age.
        Assert.Equal(new AuditSettingsResponse(12, 12, AuditRetention.MaxMonths), await admin.GetApiAsync<AuditSettingsResponse>(url));
        var set = Assert.Single(await RecordedAsync(async () => (await admin.PutApiAsync(url, new UpdateAuditSettingsRequest(null))).EnsureSuccessStatusCode()));
        Assert.Equal((AuditActions.SettingsUpdated, "audit", (Guid?)adminUser.Id), (set.Action, set.TargetName, set.ActorId));
        Assert.Equal("Păstrarea înregistrărilor: 1 an → Nu se șterg niciodată", AuditText.Line(Assert.Single(Changes(set))));
        Assert.Null((await admin.GetApiAsync<AuditSettingsResponse>(url))!.KeepMonths);
        Assert.Equal(0, await CleanAsync());
        Assert.Equal([1, 11, 13, 40], await KeptAsync());

        (await admin.PutApiAsync(url, new UpdateAuditSettingsRequest(24))).EnsureSuccessStatusCode();
        Assert.Equal(1, await CleanAsync());
        Assert.Equal([1, 11, 13], await KeptAsync());

        (await admin.PutApiAsync(url, new UpdateAuditSettingsRequest(12))).EnsureSuccessStatusCode();
        var cleaned = Assert.Single(await RecordedAsync(CleanAsync));
        Assert.Equal([1, 11], await KeptAsync());
        Assert.Equal((AuditActions.LogCleaned, AuditActor.System), (cleaned.Action, cleaned.Actor));
        Assert.Equal([new AuditChange("rows", To: "1"), new AuditChange("olderThan", To: now.AddMonths(-12).ToString("dd.MM.yyyy"))], Changes(cleaned));
        // Nothing more to delete, nothing to record.
        Assert.Empty(await RecordedAsync(CleanAsync));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"keepMonths":0}""")]
    [InlineData("""{"keepMonths":-3}""")]
    [InlineData("""{"keepMonths":1201}""")]
    public async Task A_Period_That_Makes_No_Sense_Is_Refused(string body)
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var response = await admin.PutAsync("/api/admin/settings/audit", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Only_Administrators_Choose_How_Long_It_Is_Kept()
    {
        var (manager, _) = await PersonAsync(UserRole.Manager, "Vânzări");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/admin/settings/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutApiAsync("/api/admin/settings/audit", new UpdateAuditSettingsRequest(1))).StatusCode);
    }

    [Theory]
    [InlineData("1", "1 lună")]
    [InlineData("18", "18 luni")]
    [InlineData("30", "30 de luni")]
    [InlineData("12", "1 an")]
    [InlineData("60", "5 ani")]
    [InlineData("240", "20 de ani")]
    [InlineData("never", "Nu se șterg niciodată")]
    public void A_Period_Is_Told_In_Words(string value, string expected) => Assert.Equal(expected, AuditText.Value("keepMonths", value));
}
