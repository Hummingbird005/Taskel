using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Taskel.Api.Services;
using Taskel.Api.Validation;

namespace Taskel.Api.Models;

public enum TaskPriority
{
    Low = 0,
    Medium = 1,
    High = 2
}

public class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>The user who created the task. Only they can delete or reassign it.</summary>
    [JsonIgnore]
    public Guid UserId { get; set; }
    [JsonIgnore]
    public User? Owner { get; set; }
    /// <summary>
    /// The user the task is assigned to, when that is someone other than its creator.
    /// Null means the creator keeps it. The assignee can see, edit and complete the task.
    /// </summary>
    [JsonIgnore]
    public Guid? AssigneeId { get; set; }
    [JsonIgnore]
    public User? Assignee { get; set; }
    /// <summary>
    /// The group the task was given to. While it has no assignee, every member sees it and any of
    /// them can take it; once taken, it stays linked to the group so it can be handed back.
    /// </summary>
    [JsonIgnore]
    public Guid? GroupId { get; set; }
    [JsonIgnore]
    public Group? Group { get; set; }
    /// <summary>Each time the task was passed on. People who passed it on can still read it.</summary>
    [JsonIgnore]
    public List<TaskForward> Forwards { get; set; } = [];
    /// <summary>
    /// The task this one was distributed from: its creator gave a copy of that task to this one's assignee and
    /// waits for the answer, which completing this task sends back. Null for any other task.
    /// </summary>
    public Guid? ParentTaskId { get; set; }
    [JsonIgnore]
    public TaskItem? ParentTask { get; set; }
    /// <summary>The tasks distributed from this one, one per person or group it was given to.</summary>
    [JsonIgnore]
    public List<TaskItem> Distributions { get; set; } = [];
    /// <summary>
    /// The project the task is part of, or null. Only the project's people and groups get it; all of them may read it.
    /// </summary>
    [JsonIgnore]
    public Guid? ProjectId { get; set; }
    [JsonIgnore]
    public Project? Project { get; set; }

    /// <summary>The milestone of its project the task belongs to, if any.</summary>
    public Guid? MilestoneId { get; set; }

    [JsonIgnore]
    public ProjectMilestone? Milestone { get; set; }
    /// <summary>Files attached to the task.</summary>
    [JsonIgnore]
    public List<TaskAttachment> Attachments { get; set; } = [];
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsCompleted { get; set; }
    /// <summary>
    /// The department the task belongs to: that of the person responsible for it (its assignee, else its creator),
    /// kept up to date while it is open and fixed when it is completed, so the work done in a department stays in
    /// that department's archive when people move. Set by <see cref="Data.TaskDepartments"/>, never by hand.
    /// </summary>
    [JsonIgnore]
    public string? Department { get; set; }
    /// <summary>
    /// Who held this open task when they moved to another department: it waits in the old department's
    /// <b>De realocat</b> list until a manager gives it to someone else. Null otherwise.
    /// </summary>
    [JsonIgnore]
    public Guid? ReassignFromId { get; set; }
    [JsonIgnore]
    public User? ReassignFrom { get; set; }
    /// <summary>When the task joined the <b>De realocat</b> list.</summary>
    [JsonIgnore]
    public DateTime? ReassignSince { get; set; }
    /// <summary>
    /// Who held the task before it was taken from them by a manager: from <b>De realocat</b>, or when someone replaced
    /// them in its project. Kept once the task is done, so lists, the archive and the project report show it had two
    /// people; the latest such change wins. Null for a task that never changed hands that way.
    /// </summary>
    [JsonIgnore]
    public Guid? TakenOverFromId { get; set; }
    [JsonIgnore]
    public User? TakenOverFrom { get; set; }
    /// <summary>When <see cref="TakenOverFromId"/> was set.</summary>
    [JsonIgnore]
    public DateTime? TakenOverAt { get; set; }
    /// <summary>How the task left <see cref="TakenOverFromId"/>.</summary>
    [JsonIgnore]
    public TakeoverKind? TakenOverHow { get; set; }
    /// <summary>
    /// When its creator moved or left while someone else held it: it waits in <see cref="OrphanedDepartment"/>'s
    /// <b>De realocat</b> list for a new creator, who gets the answer when it is completed. Null otherwise.
    /// </summary>
    [JsonIgnore]
    public DateTime? OrphanedSince { get; set; }
    /// <summary>The department its creator left, whose managers choose the new creator (null: the administrators).</summary>
    [JsonIgnore]
    public string? OrphanedDepartment { get; set; }
    /// <summary>
    /// First day of the period the task is worked on. Optional: together with <see cref="DueDate"/>
    /// it gives the task an interval; without it the task falls on its due date alone.
    /// </summary>
    public DateOnly? StartDate { get; set; }
    /// <summary>Calendar date the task is due, without a time or time zone. The last day of its interval.</summary>
    public DateOnly? DueDate { get; set; }
    public TaskPriority Priority { get; set; } = TaskPriority.Medium;
    /// <summary>
    /// Optional order of the task within its day, 1 first, up to 20. One person cannot have two open tasks with the
    /// same level on the same due date: see <see cref="Services.PriorityLevels"/>.
    /// </summary>
    public int? PriorityLevel { get; set; }
    /// <summary>Normalized (trimmed, lower-case, distinct) tags. See <see cref="TagList"/>.</summary>
    public List<string> Tags { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// Changes with every change of the task; given by the database. A save of a task changed since it was read fails
    /// instead of undoing the other change.
    /// </summary>
    [JsonIgnore]
    public uint Version { get; private set; }

    /// <summary>
    /// Address of the person who sent the email this task was created from. When set, completing
    /// the task requires a response, which is emailed to this address as a reply.
    /// </summary>
    public string? SourceEmailAddress { get; set; }
    /// <summary>Subject of the source email, used for the reply's "Re:" subject.</summary>
    [JsonIgnore]
    public string? SourceEmailSubject { get; set; }
    /// <summary>Message-ID of the source email, so the reply lands in the same thread.</summary>
    [JsonIgnore]
    public string? SourceEmailMessageId { get; set; }
    /// <summary>
    /// What the person who sent the task gave as guidance, e.g. when distributing an email from Outlook
    /// to several people. Shown above the task's message.
    /// </summary>
    public string? Instructions { get; set; }

    /// <summary>The response written when the task was completed.</summary>
    public string? CompletionResponse { get; set; }
    public DateTime? CompletedAt { get; set; }

    /// <summary>Why the task is on hold. Set together with <see cref="WaitingSince"/>; both null while it is not.</summary>
    public string? WaitingReason { get; set; }
    /// <summary>When the task was put on hold. A task on hold is still open: it counts as open work everywhere.</summary>
    public DateTime? WaitingSince { get; set; }

    /// <summary>Where the task stands, as people see it.</summary>
    [JsonIgnore]
    public TaskState State
    {
        get
        {
            if (IsCompleted) return TaskState.Completed;
            return WaitingSince is not null ? TaskState.Waiting : TaskState.Open;
        }
    }

    /// <summary>True when completing this task must go through a response that is emailed back.</summary>
    [JsonIgnore]
    public bool RequiresCompletionReply => !string.IsNullOrEmpty(SourceEmailAddress);

    /// <summary>
    /// The forward the task must go back along when it is completed: the latest one whose sender asked
    /// for it back and has not had it back yet. Null when completing really completes it.
    /// </summary>
    public TaskForward? PendingReturn() =>
        Forwards.Where(f => f.ReturnPending && !f.IsReturn).OrderByDescending(f => f.At).FirstOrDefault();

    /// <summary>
    /// Where the completion message of an email task is sent, for someone with <paramref name="access"/>:
    /// the email's sender when the task's creator completes it, otherwise the creator, who sent the email
    /// to Taskel. Null for a task that did not come from an email.
    /// </summary>
    public string? ReplyAddressFor(TaskAccess access)
    {
        if (!RequiresCompletionReply) return null;
        return access == TaskAccess.Creator ? SourceEmailAddress : Owner?.Email;
    }
}

public record CreateTaskRequest(
    [Required, StringLength(200, MinimumLength = 1), SafeText] string Title,
    [StringLength(2000), SafeText(Multiline = true)] string? Description,
    [DueDateRange] DateOnly? DueDate = null,
    [EnumDataType(typeof(TaskPriority))] TaskPriority Priority = TaskPriority.Medium,
    [TagList] List<string>? Tags = null,
    /// <summary>User to assign the task to. Omit to keep it yourself.</summary>
    Guid? AssigneeId = null,
    /// <summary>Group to give the task to, instead of a user. Any member can then take it.</summary>
    Guid? GroupId = null,
    /// <summary>First day of the task's interval. Needs a due date on or after it.</summary>
    [DueDateRange] DateOnly? StartDate = null,
    /// <summary>Order within the day, 1 to 20; a level already taken that day pushes the others down.</summary>
    [Range(1, PriorityLevels.Max)] int? PriorityLevel = null,
    /// <summary>The project the task is part of: one you are in, still active. Its people and groups get it.</summary>
    Guid? ProjectId = null,
    /// <summary>A milestone of that project.</summary>
    Guid? MilestoneId = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TaskInterval.Validate(StartDate, DueDate);
}

/// <summary>Puts a task in a project, or takes it out of the one it is in (null).</summary>
/// <param name="MilestoneId">A milestone of that project; none when left out.</param>
public record SetTaskProjectRequest(Guid? ProjectId = null, Guid? MilestoneId = null);

/// <summary>Full replacement of a task: omitted optional fields are reset (no due date, medium priority, no tags).</summary>
public record UpdateTaskRequest(
    [Required, StringLength(200, MinimumLength = 1), SafeText] string Title,
    [StringLength(2000), SafeText(Multiline = true)] string? Description,
    // Required: left out, it would read as false and reopen a completed task.
    [property: JsonRequired] bool IsCompleted,
    [DueDateRange] DateOnly? DueDate = null,
    [EnumDataType(typeof(TaskPriority))] TaskPriority Priority = TaskPriority.Medium,
    [TagList] List<string>? Tags = null,
    [DueDateRange] DateOnly? StartDate = null,
    /// <summary>Order within the day, 1 to 20; left out, the task has none.</summary>
    [Range(1, PriorityLevels.Max)] int? PriorityLevel = null,
    /// <summary>
    /// The <c>version</c> of the task the changes were made on: if it changed since, nothing is saved (409). Left out,
    /// the task is replaced whatever happened to it.
    /// </summary>
    uint? Version = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        TaskInterval.Validate(StartDate, DueDate);
}

/// <summary>The period a task occupies in a calendar, and the rule for giving it one.</summary>
public static class TaskInterval
{
    public static IEnumerable<ValidationResult> Validate(DateOnly? start, DateOnly? due)
    {
        if (start is null) yield break;
        if (due is null)
            yield return new ValidationResult("A start date needs a due date to end the interval.", [nameof(TaskItem.StartDate)]);
        else if (start > due)
            yield return new ValidationResult("The start date cannot be after the due date.", [nameof(TaskItem.StartDate)]);
    }
}

/// <summary>Completes a task. <see cref="Response"/> is required for tasks created from an email.</summary>
/// <param name="CloseDistributions">
/// Needed to complete a task distributed to people who have not answered yet: their tasks are closed with it.
/// </param>
/// <param name="AttachmentIds">Files of the task attached to this answer: sent with it, and with the email reply.</param>
/// <summary>A page of the archive: completed tasks older than the task list's, and where the next page starts.</summary>
public record TaskArchivePage(IReadOnlyList<TaskResponse> Tasks, DateTime? Next);

public record CompleteTaskRequest(
    [StringLength(4000), SafeText(Multiline = true)] string? Response = null,
    bool CloseDistributions = false,
    [MaxLength(20)] List<Guid>? AttachmentIds = null);

/// <summary>An answer sent without completing the task, with files of the task.</summary>
public record ReplyTaskRequest(
    [Required, StringLength(4000, MinimumLength = 1), SafeText(Multiline = true)] string Response,
    [MaxLength(20)] List<Guid>? AttachmentIds = null);

/// <summary>Where a task stands.</summary>
public enum TaskState
{
    /// <summary>Being worked on, or not started.</summary>
    Open,
    /// <summary>On hold, with a reason: waiting on someone or something.</summary>
    Waiting,
    Completed
}

/// <summary>Puts a task on hold. The reason is required: it tells everyone involved what the task waits for.</summary>
public record WaitTaskRequest([Required, StringLength(1000, MinimumLength = 1), SafeText(Multiline = true)] string Reason);

/// <summary>
/// Assigns a task to a user or to a group (not both). With neither, it returns to its creator.
/// </summary>
public record AssignTaskRequest(Guid? AssigneeId = null, Guid? GroupId = null);

/// <summary>Passes a received task on to another user or to a group: exactly one of the two.</summary>
/// <param name="ReturnToMe">
/// When the person (or group member) who gets the task completes it, it comes back to whoever forwarded
/// it, with their message, instead of being completed.
/// </param>
public record ForwardTaskRequest(
    Guid? AssigneeId = null,
    Guid? GroupId = null,
    [StringLength(500), SafeText(Multiline = true)] string? Note = null,
    bool ReturnToMe = false);

/// <summary>What the person asking may do with a task.</summary>
public enum TaskAccess
{
    /// <summary>Created it: may do everything.</summary>
    Creator,
    /// <summary>Has it assigned: may edit, complete and pass it on.</summary>
    Assignee,
    /// <summary>Belongs to the group it was given to: may read it and take it.</summary>
    Group,
    /// <summary>May only read it: passed it on earlier, or manages the person who has it.</summary>
    Viewer
}

/// <summary>A user as shown to other users: for pickers and "assigned to" labels.</summary>
/// <param name="HasLeft">Whether the person left the organization; their name then ends in "(plecat)".</param>
/// <summary>How a task was taken from the person who held it.</summary>
public enum TakeoverKind
{
    /// <summary>A manager gave it to someone else from <b>De realocat</b>, after its holder moved or left.</summary>
    Reassigned = 0,
    /// <summary>Its holder was replaced in the task's project.</summary>
    ProjectReplacement = 1,
    /// <summary>A manager took it from someone in their department and gave it to a colleague.</summary>
    ByManager = 2
}

/// <summary>Who held a task before it was taken over, when, and how.</summary>
public record TakeoverResponse(UserSummary From, DateTime At, TakeoverKind How)
{
    public static TakeoverResponse? Of(TaskItem task) =>
        task.TakenOverFrom is { } from && task.TakenOverAt is { } at
            ? new(UserSummary.From(from), at, task.TakenOverHow ?? TakeoverKind.Reassigned)
            : null;
}

/// <param name="AwayUntil">The last day of their leave, while they are on leave.</param>
public record UserSummary(Guid Id, string Email, string DisplayName, bool HasLeft = false, DateOnly? AwayUntil = null)
{
    public static UserSummary From(User user) => user.LeftAt is null
        ? new(user.Id, user.Email, user.DisplayName ?? user.Email,
            AwayUntil: user.AwayUntil is not null && Absences.IsAway(user, Absences.Today()) ? user.AwayUntil : null)
        : new(user.Id, user.Email, $"{user.DisplayName ?? user.Email} (plecat)", true);
}

/// <summary>A task as returned by the API.</summary>
public record TaskResponse(
    Guid Id,
    string Title,
    string? Description,
    bool IsCompleted,
    DateOnly? StartDate,
    DateOnly? DueDate,
    TaskPriority Priority,
    List<string> Tags,
    DateTime CreatedAt,
    string? SourceEmailAddress,
    string? CompletionResponse,
    DateTime? CompletedAt,
    TaskState State,
    string? WaitingReason,
    DateTime? WaitingSince,
    UserSummary CreatedBy,
    UserSummary? Assignee,
    GroupSummary? Group,
    IReadOnlyList<ForwardResponse> Forwards,
    IReadOnlyList<AttachmentResponse> Attachments,
    TaskAccess Access,
    string? Instructions = null,
    string? ReplyTo = null,
    UserSummary? ReturnsTo = null,
    ParentTaskSummary? DistributedFrom = null,
    IReadOnlyList<DistributionResponse>? Distributions = null,
    UserSummary? AnswersTo = null,
    int? PriorityLevel = null,
    InboxStateResponse? Inbox = null,
    ProjectSummary? Project = null,
    MilestoneSummary? Milestone = null,
    TakeoverResponse? TakenOver = null,
    uint Version = 0)
{
    /// <summary>The task's people, group and forwards must be loaded.</summary>
    /// <remarks>
    /// <see cref="ReturnsTo"/>, <see cref="ReplyTo"/> and <see cref="AnswersTo"/> are for the person asking:
    /// whether completing the task sends it back to someone, where the completion message is emailed, and who
    /// gets the answer of a distributed task. <see cref="Distributions"/> are the tasks given out from this one,
    /// when they are loaded. <see cref="Inbox"/> is added by the lists and the task's own read, for the person asking.
    /// </remarks>
    public static TaskResponse From(TaskItem task, TaskAccess access)
    {
        var returnsTo = access == TaskAccess.Assignee && !task.IsCompleted ? task.PendingReturn()?.From : null;
        return Create(task, access, returnsTo is null ? null : UserSummary.From(returnsTo),
            returnsTo is null ? task.ReplyAddressFor(access) : null);
    }

    private static TaskResponse Create(TaskItem task, TaskAccess access, UserSummary? returnsTo, string? replyTo) => new(
        task.Id, task.Title, task.Description, task.IsCompleted, task.StartDate, task.DueDate, task.Priority, task.Tags,
        task.CreatedAt, task.SourceEmailAddress, task.CompletionResponse, task.CompletedAt,
        task.State, task.WaitingReason, task.WaitingSince,
        UserSummary.From(task.Owner ?? throw new InvalidOperationException("Task owner is not loaded.")),
        task.Assignee is null ? null : UserSummary.From(task.Assignee),
        task.Group is null ? null : GroupSummary.From(task.Group),
        task.Forwards
            .OrderBy(f => f.At)
            .Select(f => new ForwardResponse(
                UserSummary.From(f.From ?? throw new InvalidOperationException("Forward sender is not loaded.")),
                f.ToUser is null ? null : UserSummary.From(f.ToUser),
                f.ToGroup is null ? null : GroupSummary.From(f.ToGroup),
                f.Note,
                f.At,
                f.IsReturn,
                f.ReturnPending,
                f.OnLeave && !f.HandedOver,
                f.HandedOver))
            .ToList(),
        task.Attachments.OrderBy(a => a.UploadedAt).Select(AttachmentResponse.From).ToList(),
        access,
        task.Instructions,
        replyTo,
        returnsTo,
        task.ParentTask is null ? null : new ParentTaskSummary(task.ParentTask.Id, task.ParentTask.Title),
        task.Distributions.Count == 0
            ? null
            : task.Distributions.OrderBy(d => d.CreatedAt).Select(DistributionResponse.From).ToList(),
        // The person a distributed task's answer goes to: whoever distributed it, its creator.
        access == TaskAccess.Assignee && task.ParentTaskId is not null && !task.IsCompleted && task.Owner is not null
            ? UserSummary.From(task.Owner)
            : null,
        task.PriorityLevel,
        Project: task.Project is null ? null : ProjectSummary.From(task.Project),
        Milestone: task.Milestone is null ? null : MilestoneSummary.From(task.Milestone),
        TakenOver: TakeoverResponse.Of(task),
        Version: task.Version);

    /// <summary>Records that <paramref name="from"/> held the task until a manager gave it to someone else.</summary>
    public static void MarkTakenOver(TaskItem task, Guid from, DateTime at, TakeoverKind how)
    {
        task.TakenOverFromId = from;
        task.TakenOverAt = at;
        task.TakenOverHow = how;
    }
}
