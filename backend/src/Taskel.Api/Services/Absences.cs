using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>What happens to a task given to someone on leave: who gets it, or why it stays with them.</summary>
public record AbsenceOutcome(User Away, User? GoesTo, AbsenceKept? Kept);

/// <summary>
/// People's leave: while someone is away, the tasks given to them go to the substitute they chose.
/// </summary>
/// <remarks>
/// Only tasks being given to a person are redirected: created for them, assigned, forwarded, distributed or
/// reassigned. What they already had, what comes back to them once done, and tasks given to a group stay as they are.
/// The step is one: a substitute who is away too gets nothing, and the task stays with the person.
/// </remarks>
public class Absences(TaskelDbContext db, ProjectPeople projects)
{
    /// <summary>The longest leave that can be set, in days.</summary>
    public const int MaxDays = 366;

    /// <summary>Today, in Romania: a leave starts and ends at midnight there.</summary>
    public static DateOnly Today() => DayOf(DateTime.UtcNow);

    public static DateOnly DayOf(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ProjectNotifier.Zone));

    public static bool IsAway(User user, DateOnly day) => user.AwayFrom <= day && user.AwayUntil >= day;

    /// <summary>
    /// What happens to a task <paramref name="giverId"/> gives today to <paramref name="userId"/>. Null when they are
    /// not on leave, or give it to themselves.
    /// </summary>
    public async Task<AbsenceOutcome?> OutcomeAsync(Guid userId, Guid giverId, Guid? projectId, CancellationToken ct)
    {
        if (userId == giverId) return null;
        var today = Today();
        // Tracked: the people go on the task's history.
        var away = await db.Users.Include(u => u.Substitute)
            .FirstOrDefaultAsync(u => u.Id == userId && u.LeftAt == null && u.AwayFrom <= today && u.AwayUntil >= today, ct);
        if (away is null) return null;
        if (away.Substitute is not { LeftAt: null } substitute) return new(away, null, AbsenceKept.NoSubstitute);
        if (substitute.Id == giverId) return new(away, null, AbsenceKept.YouAreSubstitute);
        if (IsAway(substitute, today)) return new(away, null, AbsenceKept.SubstituteAway);
        if (projectId is { } project && await projects.CannotReceiveAsync(project, substitute.Id, null, ct) is not null)
            return new(away, null, AbsenceKept.SubstituteOutsideProject);
        return new(away, substitute, null);
    }

    /// <summary>
    /// Passes a task that was just given to someone on leave on to their substitute, as a step of its history; the
    /// caller saves. Returns the person on leave, or null when the task stays where it is.
    /// </summary>
    public async Task<User?> RedirectAsync(TaskItem task, Guid giverId, CancellationToken ct)
    {
        // With nobody else, a task is with its creator; one waiting for a group is with nobody.
        if ((task.AssigneeId ?? (task.GroupId is null ? task.UserId : null)) is not { } holderId) return null;
        if (await OutcomeAsync(holderId, giverId, task.ProjectId, ct) is not { GoesTo: { } substitute } outcome) return null;

        PassOn(task, outcome.Away, substitute, giverId);
        return outcome.Away;
    }

    /// <summary>
    /// Moves a task from someone on leave to their substitute, with a step in its history; the caller saves.
    /// <paramref name="givenById"/> is the person themselves when they hand it over. Needs the task's steps loaded.
    /// </summary>
    public static void PassOn(TaskItem task, User away, User substitute, Guid givenById)
    {
        // After the step that gave it to them, however close: the history is sorted by time, kept to the microsecond.
        var at = DateTime.UtcNow;
        if (task.Forwards.Count > 0 && task.Forwards.Max(f => f.At).AddMilliseconds(1) is var next && next > at) at = next;
        task.Forwards.Add(new TaskForward
        {
            TaskId = task.Id,
            FromUserId = away.Id,
            From = away,
            ToUserId = substitute.Id,
            ToUser = substitute,
            At = at,
            OnLeave = true,
            GivenById = givenById
        });
        task.AssigneeId = substitute.Id == task.UserId ? null : substitute.Id;
        task.GroupId = null;
    }
}
