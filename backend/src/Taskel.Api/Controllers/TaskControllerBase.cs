using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Data;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>Finding a task and what the user may do with it, and checking who it may go to.</summary>
public abstract class TaskControllerBase(ITaskRepository repository, ProjectPeople projects) : ControllerBase
{
    protected ITaskRepository Repository { get; } = repository;
    protected ProjectPeople Projects { get; } = projects;

    /// <summary>The task, if the user can reach it, with what they may do with it.</summary>
    protected async Task<(TaskItem Task, TaskAccess Access)?> LoadAsync(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var task = await Repository.GetAsync(userId, id, ct);
        if (task is null) return null;
        return (task, AccessOf(task, userId, await Repository.GetGroupIdsAsync(userId, ct)));
    }

    /// <summary>What a user who can reach a task may do with it. The strongest reason wins.</summary>
    public static TaskAccess AccessOf(TaskItem task, Guid userId, IReadOnlySet<Guid> userGroups)
    {
        if (task.UserId == userId) return TaskAccess.Creator;
        if (task.AssigneeId == userId) return TaskAccess.Assignee;
        if (task.AssigneeId is null && task.GroupId is { } group && userGroups.Contains(group)) return TaskAccess.Group;
        return TaskAccess.Viewer;
    }

    protected static void ClearWaiting(TaskItem task)
    {
        task.WaitingReason = null;
        task.WaitingSince = null;
    }

    protected static bool CanWork(TaskAccess access) => access is TaskAccess.Creator or TaskAccess.Assignee;

    protected ObjectResult ReadOnly(TaskAccess access) =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: access == TaskAccess.Group
            ? "Take this task first: it is still waiting for someone in the group."
            : "You can read this task but not change it.");

    /// <summary>
    /// Who a task should go to, as stored: a user, a group, or neither when it stays with its creator
    /// (nothing chosen, or the creator named). Adds model errors for a target that does not exist
    /// or for a user and a group named together.
    /// </summary>
    protected async Task<(Guid? AssigneeId, Guid? GroupId)> ResolveTargetAsync(
        Guid creatorId, Guid? assigneeId, Guid? groupId, CancellationToken ct)
    {
        if (assigneeId is not null && groupId is not null)
        {
            ModelState.AddModelError(nameof(AssignTaskRequest.GroupId), "Choose a user or a group, not both.");
            return (null, null);
        }
        if (groupId is not null)
        {
            if (!await Repository.GroupExistsAsync(groupId.Value, ct))
                ModelState.AddModelError(nameof(AssignTaskRequest.GroupId), "The group does not exist.");
            return (null, groupId);
        }
        if (assigneeId is null || assigneeId == creatorId) return (null, null);
        if (!await Repository.UserExistsAsync(assigneeId.Value, ct))
            ModelState.AddModelError(nameof(AssignTaskRequest.AssigneeId), "The user to assign the task to does not exist.");
        return (assigneeId, null);
    }

    /// <summary>Adds a model error when a project's task would go to someone outside the project.</summary>
    protected async Task CheckProjectTargetAsync(TaskItem task, (Guid? AssigneeId, Guid? GroupId) target, CancellationToken ct)
    {
        if (task.ProjectId is not { } projectId || !ModelState.IsValid) return;
        if (await Projects.CannotReceiveAsync(projectId, target.AssigneeId, target.GroupId, ct) is { } refused)
            ModelState.AddModelError(target.GroupId is null ? nameof(AssignTaskRequest.AssigneeId) : nameof(AssignTaskRequest.GroupId), refused);
    }

    protected static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
