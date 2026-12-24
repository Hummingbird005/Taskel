using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Taskel.Api.Audit;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Attachments;

/// <summary>A file kept by <see cref="AttachmentStore"/>: a task's attachment or a project's document.</summary>
public interface IStoredFile
{
    Guid Id { get; }
    string FileName { get; }
    string StoredName { get; }
}

public static class AttachmentDownload
{
    /// <summary>
    /// Sends a stored file back. As a download of unspecified type, whatever was uploaded, so a browser never opens
    /// an uploaded page or script as part of Taskel; or, with <paramref name="view"/>, a PDF or a picture to be shown
    /// (<see cref="PreviewType"/>). Either way it is recorded in the audit log, before anything is sent.
    /// </summary>
    public static async Task<IActionResult> SendAsync(ControllerBase controller, AttachmentStore store, IStoredFile attachment,
        TaskelDbContext db, AuditChange where, ILogger logger, bool view, CancellationToken ct)
    {
        var content = store.Open(attachment.StoredName);
        if (content is null)
        {
            logger.LogError("The file of attachment {AttachmentId} is missing from disk", attachment.Id);
            return controller.Problem(statusCode: StatusCodes.Status404NotFound, title: "The file is no longer stored on the server.");
        }
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        if (view) return await ViewAsync(controller, content, attachment, db, where, ct);
        await RecordAsync(db, AuditActions.FileDownloaded, attachment, where, content, ct);

        controller.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        return controller.File(content, "application/octet-stream", attachment.FileName);
    }

    /// <summary>
    /// Sends a PDF or a picture to be shown in the browser rather than saved, with the type its content proves.
    /// Any other file is refused with 415: it can still be downloaded.
    /// </summary>
    private static async Task<IActionResult> ViewAsync(ControllerBase controller, Stream content, IStoredFile attachment,
        TaskelDbContext db, AuditChange where, CancellationToken ct)
    {
        var type = await PreviewType.OfAsync(content, ct);
        if (type is null)
        {
            await content.DisposeAsync();
            return controller.Problem(statusCode: StatusCodes.Status415UnsupportedMediaType,
                title: "This file cannot be shown in Taskel. Download it instead.");
        }

        // A PDF viewer asks for the file in pieces: that is one opening, not many.
        if (!controller.Request.Headers.ContainsKey(HeaderNames.Range) || !await db.Audit.JustOpenedAsync(attachment.Id, ct))
            await RecordAsync(db, AuditActions.FileOpened, attachment, where, content, ct);

        var headers = controller.Response.Headers;
        // A picture needs nothing but itself. The browser's PDF viewer does not start inside a sandbox, so a PDF only
        // keeps the rule that no other site may frame it; it is shown by the browser, never run as a page of Taskel.
        headers.ContentSecurityPolicy = type == PreviewType.Pdf
            ? "frame-ancestors 'self'"
            : "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'self'; sandbox";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileNameStar = attachment.FileName }.ToString();
        return controller.File(content, type, enableRangeProcessing: true);
    }

    private static async Task RecordAsync(TaskelDbContext db, string action, IStoredFile file, AuditChange where, Stream content, CancellationToken ct)
    {
        try
        {
            db.Audit.AddFile(action, file, where);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }
    }
}
