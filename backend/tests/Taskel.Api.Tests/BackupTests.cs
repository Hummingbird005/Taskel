using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Taskel.Api.Audit;
using Taskel.Api.Backups;
using Taskel.Api.Controllers;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Tests;

/// <summary>Says what a test wants about the disk of each folder.</summary>
public class FakeDisks : DiskReader
{
    public Dictionary<string, DiskSpace> Spaces { get; } = [];
    public override DiskSpace? Read(string path) => Spaces.TryGetValue(path, out var space) ? space : throw new IOException("Not there.");
}

/// <summary>A server with a backup folder. The worker first looks after minutes, so only the tests make copies; emails stay in the queue.</summary>
public class BackupApiFactory : IntegrationsApiFactory
{
    protected override string ConnectionString => WithDatabase("taskel_test_backups");
    public string Connection => ConnectionString;
    public FakeDisks Disks { get; } = new();
    public string BackupPath => Path.Combine(AttachmentsPath, "backups");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Backup:Path", BackupPath);
        builder.ConfigureServices(services =>
        {
            foreach (var worker in services.Where(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(NotificationWorker)).ToList())
                services.Remove(worker);
            services.AddSingleton<DiskReader>(Disks);
        });
    }
}

public class BackupTests(BackupApiFactory factory) : IClassFixture<BackupApiFactory>, IAsyncLifetime
{
    private const string Backups = "/api/admin/backups";

    public async Task InitializeAsync()
    {
        if (System.IO.Directory.Exists(factory.BackupPath)) System.IO.Directory.Delete(factory.BackupPath, recursive: true);
        await factory.InDbAsync(db => db.Settings.Where(s => s.Key.StartsWith("backup.")).ExecuteDeleteAsync());
        await factory.InDbAsync(db => db.OutgoingEmails.ExecuteDeleteAsync());
        factory.Disks.Spaces.Clear();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<T> ServiceAsync<T>(Func<BackupService, Task<T>> action, BackupApiFactory? from = null)
    {
        using var scope = (from ?? factory).Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupService>());
    }

    private Task<BackupCopy?> RunAsync() => ServiceAsync(s => s.RunAsync(manual: false));

    private static async Task<(TaskResponse Task, AttachmentResponse File)> TaskWithFileAsync(HttpClient client, string text)
    {
        var task = (await (await client.PostApiAsync("/api/tasks", new CreateTaskRequest("Ofertă", null))).Content.ReadApiAsync<TaskResponse>())!;
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var uploaded = await client.PostAsync($"/api/tasks/{task.Id}/attachments", new MultipartFormDataContent { { content, "file", "oferta.pdf" } });
        uploaded.EnsureSuccessStatusCode();
        return (task, (await uploaded.Content.ReadApiAsync<AttachmentResponse>())!);
    }

    private Task<string> StoredNameAsync(Guid id) =>
        factory.InDbAsync(db => db.Attachments.Where(a => a.Id == id).Select(a => a.StoredName).SingleAsync());

    private string BackedUp(string storedName) => Path.Combine(factory.BackupPath, "files", storedName);

    /// <summary>Makes a finished copy look older, as if made then.</summary>
    private void Age(BackupCopy copy, DateTime at)
    {
        var folder = Path.Combine(factory.BackupPath, copy.Name);
        var info = Path.Combine(folder, "backup.json");
        var line = File.ReadAllLines(info).Single(l => l.Contains("\"at\""));
        File.WriteAllText(info, File.ReadAllText(info).Replace(line, $"  \"at\": \"{at:O}\","));
        System.IO.Directory.Move(folder, Path.Combine(factory.BackupPath, BackupFolder.NameFor(at)));
    }

    [Fact]
    public async Task A_Copy_Holds_The_Database_And_The_Files_And_Can_Be_Restored()
    {
        var (client, user) = await factory.CreateUserAsync();
        var (task, file) = await TaskWithFileAsync(client, "conținutul ofertei");
        var stored = await StoredNameAsync(file.Id);

        var copy = (await RunAsync())!;
        Assert.Equal("conținutul ofertei", await File.ReadAllTextAsync(BackedUp(stored)));
        var folder = Path.Combine(factory.BackupPath, copy.Name);
        Assert.Contains(stored, await File.ReadAllLinesAsync(Path.Combine(folder, BackupFolder.ListFile)));
        Assert.Equal(await factory.InDbAsync(async db => (await db.Database.GetAppliedMigrationsAsync()).Last()), copy.Migration);
        Assert.Equal(0, copy.MissingFiles);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(factory.BackupPath));

        // Restored into an empty database, as an administrator would.
        const string restored = "taskel_test_backups_restored";
        await SqlAsync(factory.Connection, $"DROP DATABASE IF EXISTS {restored}");
        await SqlAsync(factory.Connection, $"CREATE DATABASE {restored}");
        try
        {
            var target = new NpgsqlConnectionStringBuilder(factory.Connection) { Database = restored, Pooling = false }.ConnectionString;
            await PgRestoreAsync(target, Path.Combine(folder, BackupFolder.DumpFile));
            Assert.Equal(user.Email, await SqlAsync(target, $"""SELECT "Email" FROM users WHERE "Id" = '{user.Id}'"""));
            Assert.Equal(stored, await SqlAsync(target, $"""SELECT "StoredName" FROM task_attachments WHERE "TaskId" = '{task.Id}'"""));
        }
        finally
        {
            await SqlAsync(factory.Connection, $"DROP DATABASE {restored}");
        }
    }

    private static async Task<object?> SqlAsync(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        return await command.ExecuteScalarAsync();
    }

    private static async Task PgRestoreAsync(string connection, string dump)
    {
        var bin = Environment.GetEnvironmentVariable("Backup__PostgresBin");
        var start = new ProcessStartInfo(bin is null ? "pg_restore" : Path.Combine(bin, "pg_restore"));
        start.ArgumentList.Add("--exit-on-error");
        start.ArgumentList.Add("--dbname=" + new NpgsqlConnectionStringBuilder(connection).Database);
        start.ArgumentList.Add(dump);
        foreach (var (name, value) in PostgresTools.ConnectionVariables(connection)) start.Environment[name] = value;
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public async Task A_File_Is_Copied_Once_And_Deleted_With_The_Last_Copy_That_Needs_It()
    {
        var (client, _) = await factory.CreateUserAsync();
        var (task, file) = await TaskWithFileAsync(client, "vechi");
        var stored = await StoredNameAsync(file.Id);
        var old = (await RunAsync())!;
        File.SetLastWriteTimeUtc(BackedUp(stored), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Age(old, DateTime.UtcNow.AddDays(-3));

        // Gone from Taskel, but the older copy still needs it.
        (await client.DeleteAsync($"/api/tasks/{task.Id}/attachments/{file.Id}")).EnsureSuccessStatusCode();
        await ServiceAsync(async s => { await s.SetPlanAsync(new BackupPlan("02:00", 2, 0, 0)); return 0; });
        var second = (await RunAsync())!;
        Assert.Equal(2020, File.GetLastWriteTimeUtc(BackedUp(stored)).Year);
        Assert.DoesNotContain(stored, await File.ReadAllLinesAsync(Path.Combine(factory.BackupPath, second.Name, BackupFolder.ListFile)));

        // What is not Taskel's in the folder stays.
        var note = Path.Combine(factory.BackupPath, "files", "citeste.txt");
        await File.WriteAllTextAsync(note, "al meu");
        Age(second, DateTime.UtcNow.AddDays(-1));
        await ServiceAsync(async s => { await s.SetPlanAsync(new BackupPlan("02:00", 1, 0, 0)); return 0; });
        await RunAsync();
        Assert.Equal(2, (await ServiceAsync(s => s.ListAsync()))!.Count);
        Assert.False(File.Exists(BackedUp(stored)));
        Assert.True(File.Exists(note));
    }

    [Fact]
    public async Task What_An_Interrupted_Copy_Left_Is_Cleaned_And_A_File_Lost_By_The_Server_Is_Counted()
    {
        var (client, _) = await factory.CreateUserAsync();
        var (_, file) = await TaskWithFileAsync(client, "pierdut");
        var stored = await StoredNameAsync(file.Id);
        File.Delete(Path.Combine(factory.AttachmentsPath, stored));
        var half = Path.Combine(factory.BackupPath, "taskel-2026-01-01_02-00-00.partial");
        System.IO.Directory.CreateDirectory(half);
        Assert.Empty((await ServiceAsync(s => s.ListAsync()))!);

        var copy = (await RunAsync())!;
        Assert.False(System.IO.Directory.Exists(half));
        Assert.Equal(1, copy.MissingFiles);
        Assert.DoesNotContain(stored, await File.ReadAllLinesAsync(Path.Combine(factory.BackupPath, copy.Name, BackupFolder.ListFile)));
        await client.DeleteAsync($"/api/tasks/{file.Id}");
        await factory.InDbAsync(db => db.Attachments.Where(a => a.Id == file.Id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task A_Failure_Is_Shown_Until_A_Copy_Succeeds_And_Leaves_The_Others_Alone()
    {
        var (admin, _) = await factory.CreateAdminAsync();
        var good = (await RunAsync())!;
        var files = Path.Combine(factory.BackupPath, "files");
        System.IO.Directory.Delete(files, recursive: true);
        await File.WriteAllTextAsync(files, "not a folder");

        await Assert.ThrowsAsync<BackupException>(RunAsync);
        var status = (await admin.GetApiAsync<BackupsResponse>(Backups))!;
        Assert.Equal(BackupProblems.Folder, status.LastFailure!.Problem);
        Assert.Equal(good.Name, Assert.Single(status.Copies).Name);

        // Not tried again at once, then again an hour later.
        var worker = factory.Services.GetRequiredService<BackupWorker>();
        var tomorrow = DateTime.UtcNow.AddDays(1);
        Assert.False(await ServiceAsync(s => worker.IsDueAsync(s, DateTime.UtcNow.AddMinutes(59), default)));
        Assert.True(await ServiceAsync(s => worker.IsDueAsync(s, tomorrow, default)));

        File.Delete(files);
        await RunAsync();
        Assert.Null((await admin.GetApiAsync<BackupsResponse>(Backups))!.LastFailure);
        Assert.False(await ServiceAsync(s => worker.IsDueAsync(s, DateTime.UtcNow, default)));
    }

    private Task<List<OutgoingEmail>> MailsToAsync(Guid id) =>
        factory.InDbAsync(db => db.OutgoingEmails.AsNoTracking().Where(e => e.RecipientId == id).OrderBy(e => e.Id).ToListAsync());

    private Task SetGoodAsync(DateTime at) => factory.InDbAsync(async db =>
    {
        await db.Settings.Where(s => s.Key == BackupService.LastGoodSetting)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, $"{{\"at\":\"{at:O}\"}}"));
        return 0;
    });

    [Fact]
    public async Task Administrators_Are_Emailed_Once_A_Day_While_Copies_Fail()
    {
        var (_, admin) = await factory.CreateAdminAsync();
        var (_, person) = await factory.CreateUserAsync();
        var (_, quiet) = await factory.CreateAdminAsync();
        await factory.InDbAsync(db => db.Users.Where(u => u.Id == quiet.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailNotifications, false)));
        System.IO.Directory.CreateDirectory(factory.BackupPath);
        var files = Path.Combine(factory.BackupPath, "files");
        await File.WriteAllTextAsync(files, "not a folder");

        await Assert.ThrowsAsync<BackupException>(RunAsync);
        await Assert.ThrowsAsync<BackupException>(RunAsync);
        var mail = Assert.Single(await MailsToAsync(admin.Id));
        Assert.Equal("Copia de siguranță Taskel nu a reușit", mail.Subject);
        Assert.Contains("Încă nu există nicio copie bună.", mail.Body);
        // What the system said names the folder, and stays in the interface.
        Assert.DoesNotContain(factory.BackupPath, mail.Body + mail.HtmlBody);
        Assert.Empty(await MailsToAsync(person.Id));
        Assert.Empty(await MailsToAsync(quiet.Id));

        await factory.InDbAsync(db => db.Settings.Where(s => s.Key == BackupNotifier.FailureMailedSetting)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Value, $"{{\"at\":\"{DateTime.UtcNow.AddHours(-25):O}\"}}")));
        await Assert.ThrowsAsync<BackupException>(RunAsync);
        Assert.Equal(2, (await MailsToAsync(admin.Id)).Count);

        // After a good one, the next failure is news again.
        File.Delete(files);
        await RunAsync();
        System.IO.Directory.Delete(files, recursive: true);
        await File.WriteAllTextAsync(files, "not a folder");
        await Assert.ThrowsAsync<BackupException>(RunAsync);
        Assert.Contains("Ultima copie bună este din", (await MailsToAsync(admin.Id))[2].Body);
    }

    [Fact]
    public async Task Administrators_Are_Warned_When_The_Last_Good_Copy_Is_Old()
    {
        var (person, _) = await factory.CreateUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync($"{Backups}/warnings")).StatusCode);
        var (admin, _) = await factory.CreateAdminAsync();
        async Task<BackupWarnings> WarningsAsync() => (await admin.GetApiAsync<BackupWarnings>($"{Backups}/warnings"))!;
        Assert.False((await WarningsAsync()).Stale);

        var copy = (await RunAsync())!;
        await SetGoodAsync(DateTime.UtcNow.AddHours(-47));
        Assert.False((await WarningsAsync()).Stale);
        await SetGoodAsync(DateTime.UtcNow.AddHours(-49));
        Assert.True((await WarningsAsync()).Stale);

        // After a restore the database knows only of an older copy; the folder knows better.
        var worker = ActivatorUtilities.CreateInstance<BackupWorker>(factory.Services);
        Assert.False(await ServiceAsync(s => worker.IsDueAsync(s, copy.At, default)));
        var known = await WarningsAsync();
        Assert.False(known.Stale);
        Assert.Equal(copy.At, known.LastGoodAt!.Value, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task A_Disk_Almost_Full_Is_Told_Once_A_Week()
    {
        const long gb = 1L << 30;
        var (client, admin) = await factory.CreateAdminAsync();
        Task CheckAsync(DateTime at) => ServiceAsync(async s => { await s.CheckDisksAsync(at); return 0; });
        async Task<string[]> LowAsync() =>
            [.. (await client.GetApiAsync<BackupWarnings>($"{Backups}/warnings"))!.LowDisks.Select(d => d.Kind)];
        var now = DateTime.UtcNow;
        var disks = factory.Disks.Spaces;

        // A tenth of a large disk is plenty, and so is a small part of nothing.
        disks[factory.AttachmentsPath] = new DiskSpace(30 * gb, 1000 * gb);
        disks[factory.BackupPath] = new DiskSpace(11 * gb, 100 * gb);
        await CheckAsync(now);
        Assert.Empty(await LowAsync());
        Assert.Equal(2, (await client.GetApiAsync<BackupsResponse>(Backups))!.Disks.Count);
        Assert.Empty(await MailsToAsync(admin.Id));

        disks[factory.BackupPath] = new DiskSpace(9 * gb + gb / 2, 100 * gb);
        await CheckAsync(now);
        await CheckAsync(now);
        Assert.Equal([DiskState.Backups], await LowAsync());
        Assert.Contains("Pe discul cu copiile de siguranță mai sunt liberi 9,5 GB din 100 GB.", Assert.Single(await MailsToAsync(admin.Id)).Body);

        // One that does not answer for a while is not news when it is back.
        disks.Remove(factory.BackupPath);
        await CheckAsync(now);
        Assert.Equal([DiskState.Backups], await LowAsync());
        disks[factory.BackupPath] = new DiskSpace(5 * gb, 100 * gb);
        await CheckAsync(now);
        Assert.Single(await MailsToAsync(admin.Id));
        await CheckAsync(now.AddDays(8));
        Assert.Equal(2, (await MailsToAsync(admin.Id)).Count);

        // On one disk, told once.
        disks[factory.AttachmentsPath] = disks[factory.BackupPath] = new DiskSpace(gb, 100 * gb);
        await CheckAsync(now);
        Assert.Equal([DiskState.Both], await LowAsync());
    }

    [Fact]
    public void The_Space_Of_A_Folder_Not_Made_Yet_Is_That_Of_Its_Disk()
    {
        var space = new DiskReader().Read(Path.Combine(Path.GetTempPath(), "taskel-not-there", "deeper"))!;
        Assert.InRange(space.FreeBytes, 0, space.TotalBytes);
        Assert.True(space.TotalBytes > 0);
    }

    [Fact]
    public async Task The_Restore_Script_Puts_A_Copy_Back_And_Keeps_The_Database_It_Replaces()
    {
        if (OperatingSystem.IsWindows()) return;
        const string target = "taskel_test_restore_script";
        async Task<List<string>> DatabasesAsync()
        {
            await using var db = new NpgsqlConnection(factory.Connection);
            await db.OpenAsync();
            await using var command = new NpgsqlCommand($"SELECT datname FROM pg_database WHERE datname LIKE '{target}%' ORDER BY 1", db);
            await using var reader = await command.ExecuteReaderAsync();
            var names = new List<string>();
            while (await reader.ReadAsync()) names.Add(reader.GetString(0));
            return names;
        }
        async Task DropAsync()
        {
            foreach (var name in await DatabasesAsync()) await SqlAsync(factory.Connection, $"DROP DATABASE \"{name}\"");
        }

        var (client, user) = await factory.CreateUserAsync();
        var (_, file) = await TaskWithFileAsync(client, "de restaurat");
        var stored = await StoredNameAsync(file.Id);
        var copy = (await RunAsync())!;
        var attachments = System.IO.Directory.CreateTempSubdirectory("taskel-restore-").FullName;
        var script = Path.Combine(AppContext.BaseDirectory, "../../../../../../scripts/restore/taskel-restore.sh");
        async Task<(int Code, string Output)> RestoreAsync()
        {
            var start = new ProcessStartInfo("bash") { RedirectStandardOutput = true, RedirectStandardError = true };
            var owner = new NpgsqlConnectionStringBuilder(factory.Connection).Username!;
            foreach (var argument in new[] { script, "--yes", "--service", "", "--database", target, "--owner", owner, "--attachments", attachments,
                         Path.Combine(factory.BackupPath, copy.Name) }) start.ArgumentList.Add(argument);
            foreach (var (name, value) in PostgresTools.ConnectionVariables(factory.Connection)) start.Environment[name] = value;
            if (Environment.GetEnvironmentVariable("Backup__PostgresBin") is { } bin)
                start.Environment["PATH"] = bin + ":" + Environment.GetEnvironmentVariable("PATH");
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return (process.ExitCode, output + await errors);
        }

        await DropAsync();
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(factory.Connection) { Database = target, Pooling = false }.ConnectionString;
            await SqlAsync(factory.Connection, $"CREATE DATABASE {target}");
            await SqlAsync(connection, "CREATE TABLE before_restore (id int)");
            var (code, output) = await RestoreAsync();
            Assert.True(code == 0, output);
            Assert.Equal(user.Email, await SqlAsync(connection, $"""SELECT "Email" FROM users WHERE "Id" = '{user.Id}'"""));
            Assert.Equal("de restaurat", await File.ReadAllTextAsync(Path.Combine(attachments, stored)));
            var kept = Assert.Single(await DatabasesAsync(), d => d.Contains("_inainte_"));
            Assert.Equal(0L, await SqlAsync(new NpgsqlConnectionStringBuilder(connection) { Database = kept }.ConnectionString, "SELECT count(*) FROM before_restore"));

            // A copy that is not whole changes nothing.
            var databases = await DatabasesAsync();
            File.Delete(BackedUp(stored));
            (code, output) = await RestoreAsync();
            Assert.Equal(1, code);
            Assert.Contains(stored, output);
            Assert.Equal(databases, await DatabasesAsync());
        }
        finally
        {
            await DropAsync();
            System.IO.Directory.Delete(attachments, recursive: true);
        }
    }

    [Fact]
    public async Task Two_Servers_Do_Not_Make_A_Copy_At_Once()
    {
        await using var other = new NpgsqlConnection(factory.Connection + ";Pooling=false");
        await other.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT pg_advisory_lock({BackupService.Lock})", other);
        await command.ExecuteScalarAsync();
        Assert.Null(await RunAsync());
        await other.CloseAsync();
        Assert.NotNull(await RunAsync());
    }

    [Fact]
    public async Task An_Administrator_Starts_A_Copy_And_Sets_The_Plan_And_Both_Are_Recorded()
    {
        var (person, _) = await factory.CreateUserAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await person.GetAsync(Backups)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await person.PostAsync(Backups, null)).StatusCode);

        var (admin, user) = await factory.CreateAdminAsync();
        var before = (await admin.GetApiAsync<BackupsResponse>(Backups))!;
        Assert.Equal((factory.BackupPath, null, BackupPlan.Default), (before.Folder, before.Problem, before.Plan));
        Assert.NotNull(before.NextAt);

        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync(Backups, null)).StatusCode);
        var status = before;
        for (var i = 0; i < 100 && status.Copies.Count == 0; i++)
        {
            await Task.Delay(200);
            status = (await admin.GetApiAsync<BackupsResponse>(Backups))!;
        }
        Assert.True(Assert.Single(status.Copies).Manual);

        foreach (var wrong in new object[]
                 {
                     new { time = "25:00", keepDaily = 7, keepWeekly = 4, keepMonthly = 6 },
                     new { time = "02:00", keepDaily = 0, keepWeekly = 4, keepMonthly = 6 },
                     new { time = "02:00", keepDaily = 7, keepWeekly = 4 }
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutApiAsync($"{Backups}/plan", wrong)).StatusCode);
        var saved = await admin.PutApiAsync($"{Backups}/plan", new { time = "23:30", keepDaily = 10, keepWeekly = 0, keepMonthly = 6 });
        Assert.Equal(new BackupPlan("23:30", 10, 0, 6), (await saved.Content.ReadApiAsync<BackupsResponse>())!.Plan);

        var log = await factory.InDbAsync(db => db.AuditEntries.AsNoTracking().Where(e => e.ActorId == user.Id && e.TargetName == "backups")
            .OrderBy(e => e.Id).ToListAsync());
        Assert.Equal([AuditActions.BackupStarted, AuditActions.SettingsUpdated], log.Select(e => e.Action));
        Assert.Equal(["Ora copiei zilnice: 02:00 → 23:30", "Copii zilnice păstrate: 7 → 10", "Copii săptămânale păstrate: 4 → 0"],
            AuditTrail.ReadChanges(log[1].Changes).Select(AuditText.Line));
    }

    [Fact]
    public async Task Without_A_Usable_Folder_Or_Tools_The_Page_Says_So()
    {
        async Task<(BackupsResponse Status, HttpStatusCode Start)> WithAsync(string key, string value)
        {
            await using var server = factory.WithWebHostBuilder(b => b.UseSetting(key, value));
            var (_, user) = await factory.CreateAdminAsync();
            var client = server.CreateClient();
            (await client.PostApiAsync("/api/auth/login", new LoginRequest(user.Email, "test-password-123"))).EnsureSuccessStatusCode();
            var status = (await client.GetApiAsync<BackupsResponse>(Backups))!;
            return (status, status.Folder is null ? (await client.PostAsync(Backups, null)).StatusCode : HttpStatusCode.OK);
        }

        var off = await WithAsync("Backup:Path", "");
        Assert.Equal((null, null, null, HttpStatusCode.Conflict), (off.Status.Folder, off.Status.Problem, off.Status.NextAt, off.Start));
        Assert.Equal(BackupProblems.RelativeFolder, (await WithAsync("Backup:Path", "data/backups")).Status.Problem);
        Assert.Equal(BackupProblems.Tools, (await WithAsync("Backup:PostgresBin", "/nowhere")).Status.Problem);
    }

    private static DateTime Utc(string text) => DateTime.SpecifyKind(DateTime.Parse(text), DateTimeKind.Utc);

    [Fact]
    public void The_Time_Is_Romanias_Also_When_The_Clock_Changes()
    {
        var plan = BackupPlan.Default;
        Assert.Equal(Utc("2026-12-25 00:00"), plan.PreviousRun(Utc("2026-12-25 00:00")));
        Assert.Equal(Utc("2026-12-24 00:00"), plan.PreviousRun(Utc("2026-12-24 23:59")));
        Assert.Equal(Utc("2026-12-26 00:00"), plan.NextRun(Utc("2026-12-25 00:00")));
        Assert.Equal(Utc("2026-06-30 23:00"), plan.PreviousRun(Utc("2026-07-01 08:00")));
        // On 29 March 2026 the clock goes from 03:00 to 04:00.
        Assert.Equal(Utc("2026-03-29 01:30"), (plan with { Time = "03:30" }).PreviousRun(Utc("2026-03-29 12:00")));
    }

    [Fact]
    public void Daily_Weekly_And_Monthly_Copies_Are_Kept()
    {
        var now = Utc("2026-12-25 09:00");
        static BackupCopy At(DateTime at) => new(BackupFolder.NameFor(at), at, false, null, 1, 0, 0, 0);
        var copies = Enumerable.Range(0, 400).Select(d => At(Utc("2026-12-25 00:00").AddDays(-d))).ToList();
        // Another one the same day, by hand: both stay for two days.
        copies.Add(At(Utc("2026-12-24 15:00")));

        var kept = copies.Except(BackupPlan.Default.Expired(copies, now)).Select(c => BackupPlan.ToLocal(c.At).ToString("MM-dd HH")).ToList();
        Assert.Equal(
        [
            "12-25 02", "12-24 17", "12-24 02", "12-23 02", "12-22 02", "12-21 02", "12-20 02", "12-19 02",
            // The Sundays of two more weeks, then the ends of the months; in summer time the same UTC hour is an hour later.
            "12-13 02", "12-06 02", "11-30 02", "10-31 02", "09-30 03", "08-31 03", "07-31 03"
        ], kept.OrderDescending());

        // After a long time off, the old ones are still there.
        var old = Enumerable.Range(0, 5).Select(d => At(now.AddDays(-200 - d))).ToList();
        Assert.Empty(BackupPlan.Default.Expired(old, now));
    }
}
