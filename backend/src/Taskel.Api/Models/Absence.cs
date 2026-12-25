using System.ComponentModel.DataAnnotations;

namespace Taskel.Api.Models;

/// <summary>Why a task given to someone on leave stays with them.</summary>
public enum AbsenceKept
{
    /// <summary>They chose nobody, or whoever they chose has left the organization.</summary>
    NoSubstitute,
    /// <summary>The substitute is on leave too: the task is not passed any further.</summary>
    SubstituteAway,
    /// <summary>The task is in a project the substitute is not in.</summary>
    SubstituteOutsideProject,
    /// <summary>Whoever gives the task is the substitute: it would only come back to them.</summary>
    YouAreSubstitute
}

/// <summary>The leave to set: its first and last day, both included, and who gets the tasks meanwhile.</summary>
public record SaveAbsenceRequest([Required] DateOnly? From, [Required] DateOnly? Until, Guid? SubstituteId);

/// <summary>The caller's own leave, current or coming; no dates when there is none.</summary>
/// <param name="Active">It is under way today.</param>
/// <param name="SubstituteAway">The substitute's own leave, when the two overlap: tasks stay with the caller then.</param>
/// <param name="Replacing">The people who chose the caller as their substitute, for a leave under way or coming.</param>
public record AbsenceResponse(
    DateOnly? From, DateOnly? Until, bool Active, UserSummary? Substitute, AbsencePeriod? SubstituteAway,
    IReadOnlyList<ReplacedPerson> Replacing);

public record AbsencePeriod(DateOnly From, DateOnly Until);

public record ReplacedPerson(UserSummary User, DateOnly From, DateOnly Until);

/// <summary>What happens to a task given to someone today, for whoever is about to give it.</summary>
/// <param name="Until">The last day of their leave; null when they are not on leave, and then the rest is null too.</param>
/// <param name="GoesTo">Who gets the task instead of them.</param>
/// <param name="Kept">Why it stays with them, when it does.</param>
public record UserAbsenceResponse(DateOnly? Until, UserSummary? GoesTo, AbsenceKept? Kept);
