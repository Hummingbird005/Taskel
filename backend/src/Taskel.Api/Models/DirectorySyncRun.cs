namespace Taskel.Api.Models;

public enum DirectorySyncTrigger
{
    /// <summary>Started by the schedule.</summary>
    Scheduled,
    /// <summary>An administrator pressed <b>Sincronizează acum</b>.</summary>
    Manual
}

public enum DirectorySyncOutcome
{
    Running,
    /// <summary>The changes found were applied.</summary>
    Succeeded,
    /// <summary>More changes than the safety limit allows: nothing was applied; an administrator can apply them.</summary>
    Blocked,
    /// <summary>The directory could not be read, or the run stopped: nothing was applied.</summary>
    Failed
}

/// <summary>One comparison of Taskel's directory accounts with Active Directory, and what came of it.</summary>
public class DirectorySyncRun
{
    /// <summary>How many past runs are kept.</summary>
    public const int Kept = 50;

    /// <summary>How many of the moves and departures found are listed; the counts cover them all.</summary>
    public const int MaxListedChanges = 200;

    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }
    public DirectorySyncTrigger Trigger { get; set; }
    public Guid? StartedById { get; set; }
    public DirectorySyncOutcome Outcome { get; set; } = DirectorySyncOutcome.Running;
    /// <summary>Directory accounts in Taskel compared with the directory.</summary>
    public int Checked { get; set; }
    /// <summary>Accounts whose name, email, role or groups changed (moves not included).</summary>
    public int Updated { get; set; }
    public int Moved { get; set; }
    public int Left { get; set; }
    public int Reactivated { get; set; }
    /// <summary>Accounts that could not be updated; the others were.</summary>
    public int Errors { get; set; }
    /// <summary>Why it failed or was blocked.</summary>
    public string? Message { get; set; }
    /// <summary>The moves and departures found, as JSON (<see cref="DirectorySyncChange"/>), shown when a run is blocked.</summary>
    public string? Changes { get; set; }
}

/// <summary>A move or departure a run found.</summary>
/// <param name="To">The new department of a move; null for a departure.</param>
/// <param name="Reason">Why someone leaves: "missing", "disabled" or "not-in-group".</param>
public record DirectorySyncChange(Guid UserId, string Name, string? From, string? To, string? Reason);
