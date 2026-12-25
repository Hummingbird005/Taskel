using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Auth;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>How long API tokens work, for administrators.</summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can change how long API tokens work.")]
[Route("api/admin/settings/tokens")]
public class TokenSettingsController(TokenLifetime lifetime) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<TokenSettingsResponse>> Get(CancellationToken ct) =>
        Ok(new TokenSettingsResponse(await lifetime.GetMonthsAsync(ct), TokenLifetime.DefaultMonths, TokenLifetime.MaxMonths));

    /// <summary>A shorter period also shortens the tokens that have more left. The change is recorded in the log.</summary>
    [HttpPut]
    public async Task<ActionResult<TokenSettingsResponse>> Update(UpdateTokenSettingsRequest request, CancellationToken ct)
    {
        await lifetime.SetMonthsAsync(request.ValidMonths, ct);
        return await Get(ct);
    }
}
