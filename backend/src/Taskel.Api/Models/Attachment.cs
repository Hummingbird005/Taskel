using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;
using Taskel.Api.Attachments;

namespace Taskel.Api.Models;

/// <summary>A file attached to a task. The content is on disk; this is what is known about it.</summary>
public class TaskAttachment : IStoredFile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TaskId { get; set; }
    /// <summary>The name the file was uploaded with, cleaned. Shown to people; never used as a path.</summary>
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    /// <summary>The generated name of the file on disk.</summary>
    public string StoredName { get; set; } = string.Empty;
    public Guid? UploadedById { get; set; }
    public User? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// Attached to an answer: sent with it, to whoever distributed the task, and with the email reply when the task
    /// is closed.
    /// </summary>
    public bool WithAnswer { get; set; }
    /// <summary>The answer in the conversation this file came with, when it came with a copy's answer.</summary>
    public Guid? AnswerMessageId { get; set; }
}

/// <summary>
/// A document of a whole project (idea e), not of one of its tasks: a brief, a contract, a presentation. Stored like a
/// task's files, with the same size limit.
/// </summary>
public class ProjectFile : IStoredFile
{
    public const int MaxPerProject = 100;

    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long Size { get; set; }
    public string StoredName { get; set; } = string.Empty;
    public Guid? UploadedById { get; set; }
    public User? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

/// <param name="CanDelete">Whether the caller may remove it: whoever added it, or whoever manages the project.</param>
public record ProjectFileResponse(Guid Id, string FileName, long Size, string ContentType, UserSummary? UploadedBy, DateTime UploadedAt,
    bool CanDelete)
{
    public static ProjectFileResponse From(ProjectFile file, bool canDelete) => new(
        file.Id, file.FileName, file.Size, file.ContentType,
        file.UploadedBy is null ? null : UserSummary.From(file.UploadedBy), file.UploadedAt, canDelete);
}

/// <param name="CanAdd">Whether the caller may add files: the project's people and whoever manages it, while it is active.</param>
public record ProjectFilesResponse(IReadOnlyList<ProjectFileResponse> Files, bool CanAdd, int MaxFiles);

/// <summary>A value an administrator set from the interface.</summary>
public class AppSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public record AttachmentResponse(Guid Id, string FileName, long Size, string ContentType, UserSummary? UploadedBy, DateTime UploadedAt,
    bool WithAnswer = false)
{
    public static AttachmentResponse From(TaskAttachment attachment) => new(
        attachment.Id, attachment.FileName, attachment.Size, attachment.ContentType,
        attachment.UploadedBy is null ? null : UserSummary.From(attachment.UploadedBy), attachment.UploadedAt,
        attachment.WithAnswer);
}

/// <summary>What a client needs to know before offering an upload.</summary>
public record AttachmentLimitsResponse(int MaxFileSizeMb, long MaxFileSizeBytes, int MaxFilesPerTask);

/// <param name="MaxFileSizeMb">Largest file accepted, in megabytes.</param>
/// <param name="DefaultMaxFileSizeMb">The server's configured default, used until an administrator sets a value.</param>
public record AttachmentSettingsResponse(int MaxFileSizeMb, int DefaultMaxFileSizeMb, int MaxConfigurableMb);

public record UpdateAttachmentSettingsRequest([property: JsonRequired][Range(1, AttachmentOptions.MaxConfigurableMb)] int MaxFileSizeMb);
