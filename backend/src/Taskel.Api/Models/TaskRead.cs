namespace Taskel.Api.Models;

/// <summary>
/// When a user last opened a task, as a mail program remembers which messages were read. A task with activity by
/// someone else after <see cref="ReadAt"/> shows as unread in the inbox, and so does one the user marked unread.
/// </summary>
public class TaskRead
{
    public Guid UserId { get; set; }
    public Guid TaskId { get; set; }
    public DateTime ReadAt { get; set; } = DateTime.UtcNow;
    /// <summary>The user marked the task unread after reading it: it shows as unread until opened again.</summary>
    public bool MarkedUnread { get; set; }
}

/// <summary>What last happened on a task, as the inbox shows it under the subject.</summary>
public enum InboxActivityKind
{
    /// <summary>The task was created, or given to the reader.</summary>
    Created,
    /// <summary>Someone passed the task on.</summary>
    Forwarded,
    /// <summary>Someone sent a task passed with "return to me" back, with the resolution.</summary>
    Returned,
    /// <summary>The task was completed, with the answer if there was one.</summary>
    Completed,
    /// <summary>The task was put on hold, with the reason.</summary>
    Waiting,
    /// <summary>A message in the task's conversation; <see cref="InboxActivity.MessageKind"/> says which.</summary>
    Message,
    /// <summary>The task went to the substitute of someone on leave, who is the author.</summary>
    OnLeave,
    /// <summary>Someone going on leave gave the task to their substitute.</summary>
    HandedOver
}

/// <param name="Author">Who did it; null for what Taskel itself recorded.</param>
/// <param name="Text">The note, answer, reason or message that came with it, if any.</param>
public record InboxActivity(InboxActivityKind Kind, TaskMessageKind? MessageKind, UserSummary? Author, string? Text, DateTime At);

/// <summary>A task as the reader's inbox shows it.</summary>
/// <param name="Unread">Someone else did something on the task since the reader last opened it, or they marked it unread.</param>
/// <param name="LastActivityAt">When anyone last did something on the task; the inbox is sorted by it.</param>
/// <param name="Latest">That last activity, shown under the subject.</param>
/// <param name="ReadAt">When the reader last opened the task; null if never. What happened after it is new to them.</param>
public record InboxStateResponse(bool Unread, DateTime LastActivityAt, InboxActivity? Latest, DateTime? ReadAt);
