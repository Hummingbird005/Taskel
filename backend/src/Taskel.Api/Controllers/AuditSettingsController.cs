using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Audit;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>How long the audit log is kept, for administrators.</summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can change how long the audit log is kept.")]
[Route("api/admin/settings/audit")]
public class AuditSettingsController(AuditRetention retention) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AuditSettingsResponse>> Get(CancellationToken ct) =>
        Ok(new AuditSettingsResponse(await retention.GetMonthsAsync(ct), AuditRetention.DefaultMonths, AuditRetention.MaxMonths));

    /// <summary>Older entries go at the next daily clean-up, not at once. The change is recorded in the log.</summary>
    [HttpPut]
    public async Task<ActionResult<AuditSettingsResponse>> Update(UpdateAuditSettingsRequest request, CancellationToken ct)
    {
        await retention.SetMonthsAsync(request.KeepMonths, ct);
        return await Get(ct);
    }
}
