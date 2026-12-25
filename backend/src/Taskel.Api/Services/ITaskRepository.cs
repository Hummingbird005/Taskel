using Taskel.Api.Models;

namespace Taskel.Api.Services;

/// <summary>
/// Task storage. A user can reach the tasks they created, the tasks assigned to them, the unclaimed
/// tasks of the groups they belong to, and the tasks they passed on; every read is scoped to that.
/// Returned tasks have their people, group and forwards loaded.
/// </summary>
public interface ITaskRepository
{
    /// <summary>The tasks a user can reach that are open, or were completed on or after <paramref name="completedSince"/>.</summary>
    Task<IReadOnlyList<TaskItem>> GetAllAsync(Guid userId, DateTime completedSince, CancellationToken ct = default);
    /// <summary>
    /// Completed tasks the user can reach, completed before <paramref name="completedBefore"/>, newest first; with
    /// <paramref name="search"/>, only those whose title or description contains it.
    /// </summary>
    Task<IReadOnlyList<TaskItem>> GetArchiveAsync(Guid userId, DateTime completedBefore, string? search, int limit,
        CancellationToken ct = default);
    /// <summary>The task, tracked for changes, or null when the user cannot reach it.</summary>
    /// <summary>
    /// A project's tasks: every open one and those completed since <paramref name="completedSince"/>; with a
    /// <paramref name="department"/>, only those of that department.
    /// </summary>
    Task<IReadOnlyList<TaskItem>> GetProjectTasksAsync(Guid projectId, string? department, DateTime completedSince,
        CancellationToken ct = default);
    /// <summary>Whether <see cref="GetAsync"/> would find the task for this user.</summary>
    Task<bool> CanOpenAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<TaskItem?> GetAsync(Guid userId, Guid id, CancellationToken ct = default);
    Task<TaskItem> AddAsync(TaskItem item, CancellationToken ct = default);
    /// <summary>Saves changes made to a task returned by <see cref="GetAsync"/>.</summary>
    Task SaveAsync(TaskItem item, CancellationToken ct = default);
    Task DeleteAsync(TaskItem item, CancellationToken ct = default);
    Task<bool> UserExistsAsync(Guid userId, CancellationToken ct = default);
    Task<bool> GroupExistsAsync(Guid groupId, CancellationToken ct = default);
    /// <summary>
    /// Whether any task still lists a stored file. Distributed copies share their files with the task they came
    /// from, so a file is removed from disk only when no task lists it any more.
    /// </summary>
    Task<bool> IsFileSharedAsync(string storedName, CancellationToken ct = default);
    /// <summary>The groups a user belongs to.</summary>
    Task<IReadOnlySet<Guid>> GetGroupIdsAsync(Guid userId, CancellationToken ct = default);
}
