using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Attachments;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Integrations;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>
/// The steps of a task's work: passing it on, taking it from a group and handing it back, answering, putting it on
/// hold, completing it. Who may take each step is what they may do with the task (<see cref="TaskAccess"/>).
/// </summary>
[ApiController]
[Authorize]
[Route("api/Tasks")]
[Tags("Tasks")]
public class TaskStepsController(
    ITaskRepository repository, IEmailSender emailSender, TaskNotifier notifier, AttachmentStore attachments, Distributions distributions,
    PriorityLevels levels, IntegrationSettings settings, ProjectPeople projects, Absences absences, TaskelDbContext db)
    : TaskControllerBase(repository, projects)
{
    /// <summary>
    /// Passes a received task on to another user or to a group. Whoever passes it on can still read
    /// it afterwards, and the step is kept in the task's history.
    /// </summary>
    [HttpPost("{id:guid}/forward")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Forward(Guid id, ForwardTaskRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (access != TaskAccess.Assignee)
        {
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: access == TaskAccess.Creator
                ? "You created this task: assign it instead of forwarding it."
                : "Only the person the task is assigned to can forward it.");
        }

        if (request.AssigneeId is null == request.GroupId is null)
            ModelState.AddModelError(nameof(request.AssigneeId), "Choose one user or one group to forward the task to.");
        else if (request.AssigneeId == userId)
            ModelState.AddModelError(nameof(request.AssigneeId), "The task is already yours.");
        var target = await ResolveTargetAsync(task.UserId, request.AssigneeId, request.GroupId, ct);
        await CheckProjectTargetAsync(task, target, ct);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        task.Forwards.Add(new TaskForward
        {
            TaskId = task.Id,
            FromUserId = userId,
            ToUserId = request.AssigneeId,
            ToGroupId = request.GroupId,
            Note = NullIfBlank(request.Note),
            ReturnPending = request.ReturnToMe
        });
        task.AssigneeId = target.AssigneeId;
        task.GroupId = target.GroupId;
        var onLeave = await absences.RedirectAsync(task, userId, ct);
        // On someone else's day, the task keeps its level only if there is room for it.
        await levels.FitOrDropAsync(task, ct);
        await Repository.SaveAsync(task, ct);
        await notifier.TaskReceivedAsync(task, userId, TaskNotificationReason.Forwarded, NullIfBlank(request.Note), onLeave, ct);
        return Ok(TaskResponse.From(task, AccessOf(task, userId, await Repository.GetGroupIdsAsync(userId, ct))));
    }

    /// <summary>Takes a task that was given to one of the user's groups: it becomes theirs.</summary>
    [HttpPost("{id:guid}/claim")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Claim(Guid id, CancellationToken ct)
    {
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (access != TaskAccess.Group)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This task is not waiting to be taken by one of your groups.");
        }

        task.AssigneeId = User.GetUserId();
        await levels.FitOrDropAsync(task, ct);
        await Repository.SaveAsync(task, ct);
        return Ok(TaskResponse.From(task, TaskAccess.Assignee));
    }

    /// <summary>Hands a task taken from a group back to that group.</summary>
    [HttpPost("{id:guid}/release")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Release(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (access != TaskAccess.Assignee || task.GroupId is null)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "Only a task you took from a group can be handed back to it.");
        }

        task.AssigneeId = null;
        await levels.FitOrDropAsync(task, ct);
        await Repository.SaveAsync(task, ct);
        var groups = await Repository.GetGroupIdsAsync(userId, ct);
        return Ok(TaskResponse.From(task, AccessOf(task, userId, groups)));
    }

    /// <summary>
    /// Completes a task. When someone who forwarded it asked for it back, it goes back to them instead,
    /// with the message, and stays open. For a task created from an email the message is required and
    /// is emailed (see <see cref="TaskItem.ReplyAddressFor"/>); if the email cannot be sent, the task stays open.
    /// </summary>
    [HttpPost("{id:guid}/complete")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Complete(Guid id, CompleteTaskRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (!CanWork(access)) return ReadOnly(access);
        if (task.IsCompleted)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "This task is already completed.");

        var response = NullIfBlank(request.Response);
        var openCopies = task.Distributions.Count(c => !c.IsCompleted);
        if (openCopies > 0 && !request.CloseDistributions)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: openCopies == 1
                ? "1 person has not answered yet. Complete with closeDistributions to close their task too."
                : $"{openCopies} people have not answered yet. Complete with closeDistributions to close their tasks too.");
        }
        if (task.ParentTaskId is not null && access == TaskAccess.Assignee && response is null)
        {
            ModelState.AddModelError(nameof(request.Response),
                $"An answer is required: it goes to {task.Owner?.DisplayName ?? "whoever distributed the task"}.");
            return ValidationProblem(ModelState);
        }
        var answerFiles = request.AttachmentIds ?? [];
        if (answerFiles.Any(fileId => task.Attachments.All(a => a.Id != fileId)))
        {
            ModelState.AddModelError(nameof(request.AttachmentIds), "Only files of this task can be attached to its answer.");
            return ValidationProblem(ModelState);
        }
        foreach (var file in task.Attachments.Where(a => answerFiles.Contains(a.Id))) file.WithAnswer = true;
        var pending = access == TaskAccess.Assignee ? task.PendingReturn() : null;
        var replyTo = pending is null ? task.ReplyAddressFor(access) : null;
        if (task.RequiresCompletionReply && response is null)
        {
            ModelState.AddModelError(nameof(request.Response), replyTo is null
                ? "A message is required: it goes back with the task."
                : $"A response is required. It is sent to {replyTo}.");
            return ValidationProblem(ModelState);
        }

        if (pending is not null) return await ReturnAsync(task, pending, userId, response, ct);

        if (replyTo is not null)
        {
            // The email cannot be taken back: nothing may keep the task from being completed after it.
            await db.ReserveAsync(task, ct);
            if (await SendCompletionReplyAsync(task, access, replyTo, response!, answerFiles, ct) is { } failure) return failure;
            ct = CancellationToken.None;
        }

        if (openCopies > 0) await distributions.CloseOpenCopiesAsync(task, userId, ct);
        task.IsCompleted = true;
        task.CompletedAt = DateTime.UtcNow;
        task.CompletionResponse = response;
        ClearWaiting(task);
        foreach (var forward in task.Forwards) forward.ReturnPending = false;
        await Repository.SaveAsync(task, ct);
        // A copy's answer goes to the task it was distributed from.
        await distributions.CopyCompletedAsync(task, userId, response, ct);
        return Ok(TaskResponse.From(task, access));
    }

    /// <summary>
    /// Sends an answer without completing the task, to where completing it would send one: by email for a task that
    /// came from an email, to whoever distributed a copy, to whoever forwarded it and asked for it back, or to whoever
    /// gave it. The answer stays in the task's conversation, with the files chosen; the task stays open.
    /// </summary>
    [HttpPost("{id:guid}/reply")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskMessageResponse>> Reply(Guid id, ReplyTaskRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (!CanWork(access)) return ReadOnly(access);
        if (task.IsCompleted)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "This task is already completed.");
        var fileIds = request.AttachmentIds ?? [];
        if (fileIds.Any(fileId => task.Attachments.All(a => a.Id != fileId)))
        {
            ModelState.AddModelError(nameof(request.AttachmentIds), "Only files of this task can be attached to its answer.");
            return ValidationProblem(ModelState);
        }
        var text = request.Response.Trim().Replace("\r\n", "\n");

        TaskMessage message;
        if (task.ParentTaskId is not null && access == TaskAccess.Assignee)
        {
            message = await distributions.CopyRepliedAsync(task, userId, text, fileIds, ct);
        }
        else
        {
            var pending = access == TaskAccess.Assignee ? task.PendingReturn() : null;
            var replyTo = pending is null ? task.ReplyAddressFor(access) : null;
            Guid? tell = pending?.FromUserId ?? (replyTo is null && access == TaskAccess.Assignee ? task.UserId : null);
            if (replyTo is null && tell is null)
            {
                return Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "There is no one to answer: this task is yours and did not come from an email.");
            }
            if (replyTo is not null
                && await SendCompletionReplyAsync(task, access, replyTo, text, fileIds, ct, completed: false) is { } failure)
                return failure;

            message = await distributions.RepliedAsync(task, userId, text, fileIds, replyTo, tell, ct);
        }
        var files = await distributions.AnswerFilesAsync(task.Id, ct);
        return Ok(TaskMessageResponse.From(message, files[message.Id]));
    }

    /// <summary>
    /// Puts an open task on hold, with the reason it waits. Calling it again on a task already on hold
    /// replaces the reason and keeps the date it started waiting.
    /// </summary>
    [HttpPost("{id:guid}/wait")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Wait(Guid id, WaitTaskRequest request, CancellationToken ct)
    {
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (!CanWork(access)) return ReadOnly(access);
        if (task.IsCompleted)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "A completed task cannot be put on hold. Reopen it first.");

        var reason = NullIfBlank(request.Reason);
        if (reason is null)
        {
            ModelState.AddModelError(nameof(request.Reason), "Say what the task is waiting for.");
            return ValidationProblem(ModelState);
        }

        task.WaitingReason = reason;
        // Stored to the microsecond, PostgreSQL's precision, so the answer matches what is read back later.
        task.WaitingSince ??= DateTime.UnixEpoch.AddTicks((DateTime.UtcNow - DateTime.UnixEpoch).Ticks / 10 * 10);
        await Repository.SaveAsync(task, ct);
        return Ok(TaskResponse.From(task, access));
    }

    /// <summary>Takes a task off hold: it is open again.</summary>
    [HttpPost("{id:guid}/resume")]
    [Atomic(Task = "id")]
    public async Task<ActionResult<TaskResponse>> Resume(Guid id, CancellationToken ct)
    {
        var found = await LoadAsync(id, ct);
        if (found is null) return NotFound();
        var (task, access) = found.Value;
        if (!CanWork(access)) return ReadOnly(access);
        if (task.State != TaskState.Waiting)
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "This task is not on hold.");

        ClearWaiting(task);
        await Repository.SaveAsync(task, ct);
        return Ok(TaskResponse.From(task, access));
    }

    /// <summary>Sends the task back to whoever forwarded it and asked for it back, with the resolution.</summary>
    private async Task<ActionResult<TaskResponse>> ReturnAsync(
        TaskItem task, TaskForward pending, Guid userId, string? response, CancellationToken ct)
    {
        pending.ReturnPending = false;
        task.Forwards.Add(new TaskForward
        {
            TaskId = task.Id,
            FromUserId = userId,
            ToUserId = pending.FromUserId,
            Note = response,
            IsReturn = true
        });
        task.AssigneeId = pending.FromUserId == task.UserId ? null : pending.FromUserId;
        task.GroupId = null;
        await levels.FitOrDropAsync(task, ct);
        ClearWaiting(task);
        await Repository.SaveAsync(task, ct);
        await notifier.TaskReceivedAsync(task, userId, TaskNotificationReason.Returned, response, ct: ct);
        return Ok(TaskResponse.From(task, AccessOf(task, userId, await Repository.GetGroupIdsAsync(userId, ct))));
    }

    /// <summary>The most an email reply carries in files; beyond it, files are named and left in Taskel.</summary>
    public const long MaxReplyAttachmentBytes = 20L * 1024 * 1024;

    /// <summary>
    /// Emails the completion message of an email task, as a reply in the original email's thread (see
    /// <see cref="ReplyComposer"/>). To the task's creator, a colleague, it carries the history in Taskel and every
    /// file sent with an answer; to the email's sender, only the answer, the files attached to it now and their own
    /// email quoted. Null when it was sent; otherwise the answer to give.
    /// </summary>
    private async Task<ObjectResult?> SendCompletionReplyAsync(
        TaskItem task, TaskAccess access, string to, string response, IReadOnlyCollection<Guid> answerFiles, CancellationToken ct,
        bool completed = true)
    {
        var internalReply = access != TaskAccess.Creator;
        var closedBy = (internalReply ? task.Assignee : task.Owner) ?? throw new InvalidOperationException("Task people are not loaded.");
        var messages = internalReply ? await distributions.ConversationAsync(task.Id, ct) : [];

        var candidates = task.Attachments
            // An answer sent while the task stays open carries only the files chosen for it.
            .Where(a => internalReply && completed ? a.WithAnswer : answerFiles.Contains(a.Id))
            .OrderBy(a => a.UploadedAt)
            .ToList();
        var sent = new List<TaskAttachment>();
        var tooLarge = new List<string>();
        long total = 0;
        foreach (var file in candidates)
        {
            if (total + file.Size > MaxReplyAttachmentBytes) tooLarge.Add(file.FileName);
            else
            {
                sent.Add(file);
                total += file.Size;
            }
        }

        var (text, html) = ReplyComposer.Compose(task, closedBy, response, messages, internalReply,
            [.. sent.Select(f => f.FileName)], tooLarge, completed, TaskNotifier.LinkTo(task, settings.Notifications.PublicUrl));
        var files = sent.Select(f => new ReplyAttachment(f.FileName, f.ContentType, () => attachments.Open(f.StoredName))).ToList();
        try
        {
            await emailSender.SendReplyAsync(
                new ReplyEmail(to, task.SourceEmailSubject, text, task.SourceEmailMessageId, html, files,
                    new Sender(string.IsNullOrWhiteSpace(closedBy.DisplayName) ? closedBy.Email : closedBy.DisplayName, closedBy.Email)), ct);
            return null;
        }
        catch (EmailNotConfiguredException)
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Email sending is not set up on the Taskel server, so the reply cannot be sent."
                       + (completed ? " The task was not completed." : ""));
        }
        catch (EmailSendException)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway,
                title: "The reply email could not be sent." + (completed ? " The task was not completed." : "") + " Try again.");
        }
    }
}
