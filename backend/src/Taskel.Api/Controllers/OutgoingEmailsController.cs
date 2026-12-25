using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Email;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>The notifications that wait to be sent and those that could not be, for administrators.</summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can see the emails that were not sent.")]
[Route("api/admin/outgoing-emails")]
public class OutgoingEmailsController(NotificationSender notifications, NotificationQueue queue) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<OutgoingEmailsResponse>> Get(CancellationToken ct) =>
        Ok(await notifications.StatusAsync(DateTime.UtcNow, ct));

    /// <summary>Tries emails that were given up again, for another day; all of them, and those that wait, when none are named.</summary>
    [HttpPost("retry")]
    public async Task<ActionResult<OutgoingEmailsResponse>> Retry(OutgoingEmailsRequest request, CancellationToken ct)
    {
        await notifications.RetryAsync(request.Ids, ct);
        queue.Resume();
        return await Get(ct);
    }

    /// <summary>Deletes emails that were given up.</summary>
    [HttpPost("discard")]
    public async Task<ActionResult<OutgoingEmailsResponse>> Discard(OutgoingEmailsRequest request, CancellationToken ct)
    {
        await notifications.DiscardAsync(request.Ids, ct);
        return await Get(ct);
    }
}
