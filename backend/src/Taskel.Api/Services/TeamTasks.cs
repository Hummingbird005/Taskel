using Microsoft.EntityFrameworkCore;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>What the pages of a manager have in common: which tasks wait for a decision, and how tasks are read.</summary>
public static class TeamTasks
{
    /// <summary>The open tasks of a department waiting to be reassigned.</summary>
    public static IQueryable<TaskItem> WaitingIn(this IQueryable<TaskItem> tasks, string department) =>
        tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && Like.Lower(t.Department) == Like.Lower(department));

    /// <summary>The waiting tasks of people who had no department: the administrators' to reassign.</summary>
    public static IQueryable<TaskItem> WaitingWithoutDepartment(this IQueryable<TaskItem> tasks) =>
        tasks.Where(t => t.ReassignFromId != null && !t.IsCompleted && t.Department == null);

    /// <summary>The open tasks waiting for a new creator, whose creator left this department.</summary>
    public static IQueryable<TaskItem> OrphanedIn(this IQueryable<TaskItem> tasks, string department) =>
        tasks.Where(t => t.OrphanedSince != null && !t.IsCompleted && Like.Lower(t.OrphanedDepartment) == Like.Lower(department));

    /// <summary>The same, for creators who had no department: the administrators'.</summary>
    public static IQueryable<TaskItem> OrphanedWithoutDepartment(this IQueryable<TaskItem> tasks) =>
        tasks.Where(t => t.OrphanedSince != null && !t.IsCompleted && t.OrphanedDepartment == null);

    /// <summary>With everything a task is answered with (<see cref="TaskResponse"/>).</summary>
    public static IQueryable<TaskItem> WithDetails(IQueryable<TaskItem> tasks) =>
        tasks
            .Include(t => t.Owner)
            .Include(t => t.Assignee)
            .Include(t => t.Group)
            .Include(t => t.Project).Include(t => t.Milestone).Include(t => t.TakenOverFrom)
            .Include(t => t.Forwards).ThenInclude(f => f.From)
            .Include(t => t.Forwards).ThenInclude(f => f.ToUser)
            .Include(t => t.Forwards).ThenInclude(f => f.ToGroup)
            .Include(t => t.Attachments).ThenInclude(a => a.UploadedBy)
            .AsSplitQuery();

    /// <summary>Whether two people, or a task and a person, are of the same department; never when one has none.</summary>
    public static bool SameDepartment(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
