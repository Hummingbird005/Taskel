using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Taskel.Api.Backups;

// Taskel.Api.Directory is about Active Directory.
using Directory = System.IO.Directory;

public record DiskSpace(long FreeBytes, long TotalBytes);

/// <summary>A disk Taskel writes to, as last looked at.</summary>
/// <param name="Kind">What is on it: <see cref="Files"/>, <see cref="Backups"/>, or <see cref="Both"/>.</param>
/// <param name="MailedAt">When administrators last got an email about it.</param>
public record DiskState(string Kind, long FreeBytes, long TotalBytes, DateTime At, DateTime? MailedAt)
{
    public const string Files = "files";
    public const string Backups = "backups";
    public const string Both = "both";
    private const long Enough = 20L << 30;

    /// <summary>Less than a tenth of it, and less than 20 GB: a tenth of a large disk is still plenty.</summary>
    public bool IsLow => FreeBytes < TotalBytes / 10 && FreeBytes < Enough;
}

/// <param name="Stale">No good copy in the last two days, though a folder is configured.</param>
/// <param name="LastGoodAt">Null when none was ever made.</param>
public record BackupWarnings(bool Stale, DateTime? LastGoodAt, IReadOnlyList<DiskState> LowDisks);

/// <summary>Asks the system how much space is left where a folder is, or will be.</summary>
public class DiskReader
{
    public virtual DiskSpace? Read(string path)
    {
        var folder = Path.GetFullPath(path);
        while (!Directory.Exists(folder))
        {
            if (Path.GetDirectoryName(folder) is not { } parent) return null;
            folder = parent;
        }
        if (!OperatingSystem.IsWindows())
        {
            var drive = new DriveInfo(folder);
            return new DiskSpace(drive.AvailableFreeSpace, drive.TotalSize);
        }
        // DriveInfo knows only drive letters, and copies are often in a shared folder. That needs the backslash.
        if (!GetDiskFreeSpaceEx(Path.TrimEndingDirectorySeparator(folder) + "\\", out var free, out var total, out _)) throw new Win32Exception();
        return new DiskSpace((long)free, (long)total);
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong freeForCaller, out ulong total, out ulong free);
}
