using System.ComponentModel;
using System.Diagnostics;
using Npgsql;

namespace Taskel.Api.Backups;

// Taskel.Api.Directory is about Active Directory.
using Directory = System.IO.Directory;

/// <summary>Why a copy could not be made; the interface has a text for each.</summary>
public static class BackupProblems
{
    /// <summary>The folder is not given as a full path.</summary>
    public const string RelativeFolder = "relative-folder";
    /// <summary>The folder cannot be read or written, or is full.</summary>
    public const string Folder = "folder";
    /// <summary>pg_dump or pg_restore was not found.</summary>
    public const string Tools = "tools";
    public const string Dump = "dump";
    /// <summary>The copy was made, but cannot be read back.</summary>
    public const string Verify = "verify";
    public const string Other = "other";
}

public class BackupException(string problem, string detail, Exception? inner = null) : Exception(detail, inner)
{
    public string Problem { get; } = problem;
}

/// <summary>Runs PostgreSQL's own programs, which make a copy that every later version can restore.</summary>
public class PostgresTools(string? configuredBin, string connectionString)
{
    /// <summary>
    /// Writes the database, as the transaction that exported <paramref name="snapshot"/> sees it, to
    /// <paramref name="file"/>.
    /// </summary>
    public Task DumpAsync(string file, string snapshot, CancellationToken ct) =>
        RunAsync("pg_dump", ["--format=custom", "--no-password", $"--snapshot={snapshot}", $"--file={file}"], BackupProblems.Dump, ct);

    /// <summary>Reads the whole copy back, as a restore would, and throws the result away.</summary>
    public Task VerifyAsync(string file, CancellationToken ct) =>
        RunAsync("pg_restore", [$"--file={(OperatingSystem.IsWindows() ? "NUL" : "/dev/null")}", file], BackupProblems.Verify, ct);

    public bool AreFound() => Find("pg_dump") is not null && Find("pg_restore") is not null;

    private async Task RunAsync(string tool, IEnumerable<string> arguments, string problem, CancellationToken ct)
    {
        var path = Find(tool) ?? throw new BackupException(BackupProblems.Tools, $"{tool} was not found.");
        var start = new ProcessStartInfo(path) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        // Not as arguments: other accounts on the server can see those.
        foreach (var (name, value) in ConnectionVariables(connectionString)) start.Environment[name] = value;

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new BackupException(BackupProblems.Tools, $"{tool} could not be started: {ex.Message}", ex);
        }
        try
        {
            var errors = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0)
                throw new BackupException(problem, errors.Trim() is { Length: > 0 } text ? text : $"{tool} ended with code {process.ExitCode}.");
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            // Until then it holds the unfinished file open.
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
    }

    private string? Find(string tool)
    {
        var file = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
        var folders = !string.IsNullOrWhiteSpace(configuredBin)
            ? [configuredBin.Trim()]
            : InstalledBins().Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        return folders.Select(f => Path.Combine(f, file)).FirstOrDefault(File.Exists);
    }

    /// <summary>Where the installers put PostgreSQL, a folder for each version, newest first.</summary>
    private static IEnumerable<string> InstalledBins()
    {
        var parent = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PostgreSQL")
            : "/usr/lib/postgresql";
        if (!Directory.Exists(parent)) return [];
        return Directory.GetDirectories(parent)
            .Select(d => (Folder: d, Version: int.TryParse(Path.GetFileName(d), out var v) ? v : 0))
            .Where(d => d.Version > 0).OrderByDescending(d => d.Version)
            .Select(d => Path.Combine(d.Folder, "bin"));
    }

    /// <summary>Taskel's own connection, as PostgreSQL's programs take it.</summary>
    public static Dictionary<string, string?> ConnectionVariables(string connectionString)
    {
        var c = new NpgsqlConnectionStringBuilder(connectionString);
        var variables = new Dictionary<string, string?>
        {
            ["PGHOST"] = c.Host,
            ["PGPORT"] = c.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PGDATABASE"] = c.Database ?? c.Username,
            ["PGUSER"] = c.Username,
            ["PGSSLMODE"] = c.SslMode switch
            {
                SslMode.VerifyCA => "verify-ca",
                SslMode.VerifyFull => "verify-full",
                var mode => mode.ToString().ToLowerInvariant()
            },
            ["PGAPPNAME"] = "Taskel backup",
            // The texts reach the interface: always in one language, whatever the server's.
            ["LC_MESSAGES"] = "C"
        };
        if (!string.IsNullOrEmpty(c.Password)) variables["PGPASSWORD"] = c.Password;
        if (!string.IsNullOrEmpty(c.Passfile)) variables["PGPASSFILE"] = c.Passfile;
        if (!string.IsNullOrEmpty(c.RootCertificate)) variables["PGSSLROOTCERT"] = c.RootCertificate;
        if (!string.IsNullOrEmpty(c.SslCertificate)) variables["PGSSLCERT"] = c.SslCertificate;
        if (!string.IsNullOrEmpty(c.SslKey)) variables["PGSSLKEY"] = c.SslKey;
        return variables;
    }
}
