using System.ComponentModel.DataAnnotations;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

/// <summary>Workload figures for one person, or summed for a department.</summary>
/// <param name="Open">Tasks not yet completed.</param>
/// <param name="Overdue">Open tasks whose due date has passed.</param>
/// <param name="DueToday">Open tasks due today.</param>
/// <param name="DueNext7Days">Open tasks due in the 7 days after today.</param>
/// <param name="HighPriorityOpen">Open tasks with high priority.</param>
/// <param name="CompletedLast7Days">Tasks completed in the last 7 days.</param>
/// <param name="CompletedLast30Days">Tasks completed in the last 30 days.</param>
public record TeamStats(
    int Open,
    int Overdue,
    int DueToday,
    int DueNext7Days,
    int HighPriorityOpen,
    int CompletedLast7Days,
    int CompletedLast30Days)
{
    public static readonly TeamStats Empty = new(0, 0, 0, 0, 0, 0, 0);

    public static TeamStats Sum(IEnumerable<TeamStats> all) => all.Aggregate(Empty, (a, b) => new TeamStats(
        a.Open + b.Open, a.Overdue + b.Overdue, a.DueToday + b.DueToday, a.DueNext7Days + b.DueNext7Days,
        a.HighPriorityOpen + b.HighPriorityOpen, a.CompletedLast7Days + b.CompletedLast7Days,
        a.CompletedLast30Days + b.CompletedLast30Days));
}

/// <summary>A task as placed on the team calendar: just enough to show and size it.</summary>
public record CalendarTask(Guid Id, string Title, DateOnly? StartDate, DateOnly DueDate, TaskPriority Priority);

/// <param name="Tasks">Open tasks with a due date that fall, at least partly, inside the requested period.</param>
/// <param name="Unscheduled">Open tasks without a due date, which no calendar can place.</param>
/// <param name="Away">Their leave, when it touches the requested period.</param>
/// <param name="Substitute">Who gets their new tasks during it.</param>
public record CalendarMember(UserSummary User, IReadOnlyList<CalendarTask> Tasks, int Unscheduled, AbsencePeriod? Away = null, UserSummary? Substitute = null);

public record TeamCalendarResponse(string? Department, DateOnly From, DateOnly To, IReadOnlyList<CalendarMember> Members);

/// <summary>How many other open tasks a user has in a period, to warn before giving them one more.</summary>
public record UserWorkloadResponse(int Count);

public record TeamMember(UserSummary User, UserRole Role, TeamStats Stats);

/// <summary>A department's people and their workload, as a manager sees it.</summary>
/// <param name="Department">The department shown; null when the manager has none set.</param>
/// <param name="ToReassign">
/// Open tasks left by people who moved or left, waiting for the manager: to give to someone, or to choose a new creator for.
/// </param>
public record TeamResponse(string? Department, IReadOnlyList<TeamMember> Members, TeamStats Totals,
    int ToReassign = 0);

/// <summary>Someone whose completed tasks are in a department's archive.</summary>
/// <param name="IsMember">Whether they are in the department now.</param>
/// <param name="Department">For someone who has moved, the department they are in now (null: none).</param>
public record ArchivePerson(UserSummary User, bool IsMember, string? Department);

/// <summary>A task waiting in a department's <b>De realocat</b> list.</summary>
/// <param name="From">Who held it when they moved.</param>
/// <param name="NowIn">The department they are in now (null: none).</param>
/// <param name="Since">When it joined the list.</param>
public record ReassignEntry(TaskResponse Task, UserSummary From, string? NowIn, DateTime Since);

/// <summary>
/// Gives waiting tasks to someone in the department, or (<paramref name="ToGroup"/>) back to the group each came from,
/// with a message, optional.
/// </summary>
public record ReassignRequest(
    [Required, MinLength(1), MaxLength(TeamLimits.MaxReassignAtOnce)] IReadOnlyList<Guid> TaskIds,
    Guid? AssigneeId,
    [StringLength(2000), SafeText] string? Note,
    bool ToGroup = false) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ToGroup == (AssigneeId is not null))
            yield return new ValidationResult("Choose a person, or give the tasks back to their groups.", [nameof(AssigneeId)]);
    }
}

/// <summary>Takes open tasks from whoever holds them and gives them to someone else in the department, with a message, optional.</summary>
public record ReassignHeldRequest(
    [Required, MinLength(1), MaxLength(TeamLimits.MaxReassignAtOnce)] IReadOnlyList<Guid> TaskIds,
    [Required] Guid? AssigneeId,
    [StringLength(2000), SafeText] string? Note);

/// <summary>How many tasks wait in a department's <b>De realocat</b> lists, for the administrators.</summary>
/// <param name="Department">Null: those of people who had no department, whom no manager answers for.</param>
/// <param name="HasManager">Whether the department has a manager, who sees them too.</param>
public record WaitingDepartment(string? Department, int Count, bool HasManager);

/// <summary>An open task whose creator moved or left while someone else held it: it waits for a new creator.</summary>
/// <param name="From">Who created it.</param>
/// <param name="NowIn">The department they are in now (null: none, or they left).</param>
/// <param name="Since">When it joined the list.</param>
public record CreatorEntry(TaskResponse Task, UserSummary From, string? NowIn, DateTime Since);

/// <summary>Makes someone in the department the creator of tasks whose creator moved or left.</summary>
public record CreatorRequest(
    [Required, MinLength(1), MaxLength(TeamLimits.MaxReassignAtOnce)] IReadOnlyList<Guid> TaskIds,
    [Required] Guid? CreatorId,
    [StringLength(2000), SafeText] string? Note);

public static class TeamLimits
{
    /// <summary>How many tasks one reassignment may give at once.</summary>
    public const int MaxReassignAtOnce = 500;
}

/// <summary>How likely a project is to miss its end, from its overdue tasks and the time left.</summary>
public enum ProjectRisk
{
    None,
    /// <summary>Worth a look: some tasks are overdue, or the end is near with a good part still open.</summary>
    Watch,
    /// <summary>Behind: many tasks overdue, the end passed with tasks open, or the end days away with most still open.</summary>
    High,
}

/// <summary>Why a project is at risk.</summary>
public enum ProjectRiskReason
{
    /// <summary>Open tasks whose due date passed.</summary>
    Overdue,
    /// <summary>The end date passed and tasks are still open.</summary>
    PastEnd,
    /// <summary>The end date is near and much is still open.</summary>
    EndNear,
    /// <summary>A milestone's due date passed with its tasks still open.</summary>
    MilestoneLate,
}

/// <summary>An open task of a project with the nearest due dates.</summary>
public record ProjectUpcomingTask(Guid Id, string Title, DateOnly DueDate, UserSummary? Responsible);

/// <summary>One person's open tasks in a project, and how many of them are overdue.</summary>
public record ProjectPersonLoad(UserSummary User, int Open, int Overdue, int CompletedLast30Days);

/// <summary>
/// A project's workload, as a manager sees it on <b>Echipă → Proiecte</b>: the whole project for its people and its
/// creator; only the tasks of the manager's department otherwise (<see cref="Department"/>).
/// </summary>
/// <param name="Department">The department the figures are limited to; null when they cover the whole project.</param>
/// <param name="Completed">All tasks completed in the project (in the scope), for the progress.</param>
/// <param name="Progress">Completed tasks out of all tasks in the scope, 0–100.</param>
/// <param name="DaysLeft">Days until the end date (negative once passed); null without one.</param>
public record ProjectWorkload(
    Guid Id, string Name, ProjectStatus Status, UserSummary? Lead, DateOnly? StartDate, DateOnly? EndDate,
    string? Department, int Open, int Overdue, int DueNext7Days, int Completed, int CompletedLast30Days, int Progress,
    int? DaysLeft, ProjectRisk Risk, IReadOnlyList<ProjectRiskReason> RiskReasons,
    IReadOnlyList<ProjectUpcomingTask> Upcoming, IReadOnlyList<ProjectPersonLoad> People,
    /// <summary>The first milestone not done yet, with its progress.</summary>
    MilestoneProgress? NextMilestone = null,
    /// <summary>How many milestones are late: due date passed, tasks still open.</summary>
    int LateMilestones = 0);

/// <summary>The projects on <b>Echipă → Proiecte</b>, those at risk first.</summary>
public record TeamProjectsResponse(string? Department, IReadOnlyList<ProjectWorkload> Projects);
