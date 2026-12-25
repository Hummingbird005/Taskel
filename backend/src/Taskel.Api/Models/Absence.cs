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
/// <param name="Summary">Back from a leave: the tasks their substitute got; null when there are none or they were seen.</param>
public record AbsenceResponse(
    DateOnly? From, DateOnly? Until, bool Active, UserSummary? Substitute, AbsencePeriod? SubstituteAway,
    IReadOnlyList<ReplacedPerson> Replacing, IReadOnlyList<ReturnedTask>? Summary = null);

public record AbsencePeriod(DateOnly From, DateOnly Until);

public record ReplacedPerson(UserSummary User, DateOnly From, DateOnly Until);

/// <summary>What happens to a task given to someone today, for whoever is about to give it.</summary>
/// <param name="Until">The last day of their leave; null when they are not on leave, and then the rest is null too.</param>
/// <param name="GoesTo">Who gets the task instead of them.</param>
/// <param name="Kept">Why it stays with them, when it does.</param>
public record UserAbsenceResponse(DateOnly? Until, UserSummary? GoesTo, AbsenceKept? Kept);

/// <summary>A task that reached the substitute because of a leave, as the person finds it on return.</summary>
/// <param name="HandedOver">They handed it over themselves; otherwise it was given to them while they were away.</param>
/// <param name="With">Who has it, or completed it; null while it waits for a group.</param>
public record ReturnedTask(
    Guid Id, string Title, DateOnly? DueDate, bool HandedOver, UserSummary? With, string? Group, bool IsCompleted, DateTime? CompletedAt);

/// <summary>Why an open task cannot be handed over to the substitute.</summary>
public enum HandoverBlocked
{
    /// <summary>The task is in a project the substitute is not in.</summary>
    OutsideProject,
    /// <summary>It was distributed, and the answers still to come would reach the person away.</summary>
    WaitingForAnswers
}

/// <summary>The caller's open tasks, to choose which ones the substitute takes over.</summary>
/// <param name="Substitute">Who would get them; null when nobody can now: no leave, no substitute, or one who is away.</param>
public record HandoverResponse(UserSummary? Substitute, IReadOnlyList<HandoverTask> Tasks);

/// <param name="Own">The caller created it: after handing it over they still have every right on it.</param>
public record HandoverTask(
    Guid Id, string Title, DateOnly? DueDate, TaskPriority Priority, string? Project, bool Own, HandoverBlocked? Blocked);

public record HandoverRequest([Required, MinLength(1), MaxLength(TeamLimits.MaxReassignAtOnce)] IReadOnlyList<Guid> TaskIds);
