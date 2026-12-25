using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Taskel.Api.Backups;

// Taskel.Api.Directory is about Active Directory.
using Directory = System.IO.Directory;

/// <summary>One finished copy, as its <c>backup.json</c> describes it.</summary>
/// <param name="Name">The name of its folder.</param>
/// <param name="At">When the data was read, in UTC.</param>
/// <param name="Manual">Asked for by an administrator.</param>
/// <param name="Migration">The last migration of the database: this version of Taskel, or a newer one, can use the copy.</param>
/// <param name="MissingFiles">Files the database names that were not on the server either.</param>
public record BackupCopy(
    string Name, DateTime At, bool Manual, string? Migration, long DatabaseBytes, int Files, long FileBytes, int MissingFiles);

/// <summary>
/// The folder of copies. Each copy is a folder with <c>database.dump</c>, <c>files.txt</c> (the stored names of its
/// files) and <c>backup.json</c>. The files are together in <c>files</c>, once each: Taskel never changes one after it
/// was uploaded. A copy in progress ends in <c>.partial</c>, and gets its name only when it is whole.
/// </summary>
public sealed partial class BackupFolder(string root)
{
    public const string DumpFile = "database.dump";
    public const string ListFile = "files.txt";
    private const string InfoFile = "backup.json";
    private const string Partial = ".partial";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private string FilesFolder => Path.Combine(root, "files");

    [GeneratedRegex(@"^taskel-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}$")]
    private static partial Regex CopyName();

    [GeneratedRegex("^[0-9a-fA-F]{32}$")]
    private static partial Regex StoredName();

    /// <summary>A name no copy has yet: the local time, a second later if one was made in the same second.</summary>
    public string NewName(DateTime utc)
    {
        while (Directory.Exists(Path.Combine(root, NameFor(utc)))) utc = utc.AddSeconds(1);
        return NameFor(utc);
    }

    public static string NameFor(DateTime utc) =>
        "taskel-" + BackupPlan.ToLocal(utc).ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

    /// <summary>The finished copies, newest first. One that cannot be read is left out, and never touched.</summary>
    public List<BackupCopy> List()
    {
        if (!Directory.Exists(root)) return [];
        var copies = new List<BackupCopy>();
        foreach (var folder in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(folder);
            if (!CopyName().IsMatch(name)) continue;
            try
            {
                var copy = JsonSerializer.Deserialize<BackupCopy>(File.ReadAllText(Path.Combine(folder, InfoFile)), Json);
                if (copy is not null && File.Exists(Path.Combine(folder, DumpFile))) copies.Add(copy with { Name = name });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Not ours, or damaged.
            }
        }
        return [.. copies.OrderByDescending(c => c.At)];
    }

    /// <summary>Starts a copy: deletes what an interrupted one left, and returns the folder to write in.</summary>
    public string Begin(string name)
    {
        CreatePrivate(root);
        CreatePrivate(FilesFolder);
        foreach (var folder in Directory.EnumerateDirectories(root, "taskel-*" + Partial))
        {
            if (CopyName().IsMatch(Path.GetFileName(folder)[..^Partial.Length])) Directory.Delete(folder, recursive: true);
        }
        foreach (var file in Directory.EnumerateFiles(FilesFolder, "*" + Partial))
        {
            if (StoredName().IsMatch(Path.GetFileName(file)[..^Partial.Length])) File.Delete(file);
        }
        var path = Path.Combine(root, name + Partial);
        CreatePrivate(path);
        return path;
    }

    /// <summary>Gives a whole copy its name.</summary>
    public void Finish(BackupCopy copy, IEnumerable<string> storedNames)
    {
        var path = Path.Combine(root, copy.Name + Partial);
        File.WriteAllLines(Path.Combine(path, ListFile), storedNames);
        File.WriteAllText(Path.Combine(path, InfoFile), JsonSerializer.Serialize(copy, Json));
        Directory.Move(path, Path.Combine(root, copy.Name));
    }

    /// <summary>Whether the file is here, whole.</summary>
    public bool HasFile(string storedName, long size)
    {
        var file = new FileInfo(FilePath(storedName));
        return file.Exists && file.Length == size;
    }

    public async Task AddFileAsync(string storedName, Stream content, CancellationToken ct)
    {
        var path = FilePath(storedName);
        await using (var file = new FileStream(path + Partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await content.CopyToAsync(file, ct);
            file.Flush(flushToDisk: true);
        }
        File.Move(path + Partial, path, overwrite: true);
    }

    /// <summary>
    /// Deletes copies, then the files no copy left needs. When the list of one of those cannot be read, no file is
    /// deleted: it may be the only one that needs it.
    /// </summary>
    public void Delete(IEnumerable<BackupCopy> copies)
    {
        foreach (var copy in copies)
        {
            var path = Path.Combine(root, copy.Name);
            // Named as unfinished first: if the server stops halfway, the rest is not taken for a copy.
            Directory.Move(path, path + Partial);
            Directory.Delete(path + Partial, recursive: true);
        }

        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in Directory.EnumerateDirectories(root).Where(f => CopyName().IsMatch(Path.GetFileName(f))))
        {
            var list = Path.Combine(folder, ListFile);
            if (!File.Exists(list)) return;
            needed.UnionWith(File.ReadLines(list));
        }
        foreach (var file in Directory.EnumerateFiles(FilesFolder))
        {
            var name = Path.GetFileName(file);
            if (StoredName().IsMatch(name) && !needed.Contains(name)) File.Delete(file);
        }
    }

    private string FilePath(string storedName) =>
        StoredName().IsMatch(storedName)
            ? Path.Combine(FilesFolder, storedName)
            : throw new InvalidOperationException("A stored file has a name Taskel does not give.");

    /// <summary>On Linux only the account Taskel runs as can open it; on Windows the parent folder's permissions apply.</summary>
    private static void CreatePrivate(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
