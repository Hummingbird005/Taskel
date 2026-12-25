namespace Taskel.Api.Backups;

/// <summary>
/// Bound from the <c>Backup</c> configuration section. Only the server's configuration says where copies go: they hold
/// everything in Taskel, and a stolen administrator account must not be able to send them somewhere else.
/// </summary>
public class BackupOptions
{
    public const string Section = "Backup";

    /// <summary>The folder copies are kept in, as a full path. Empty: no copies are made.</summary>
    public string? Path { get; set; }

    /// <summary>
    /// The folder with <c>pg_dump</c> and <c>pg_restore</c>, at least as new as the database server. Empty: the newest
    /// installed in the usual place, else those on the PATH.
    /// </summary>
    public string? PostgresBin { get; set; }
}
