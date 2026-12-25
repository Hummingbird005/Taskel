using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taskel.Api.Auth;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>
/// Manages the signed-in user's API tokens. Requires the browser session:
/// an API token cannot be used to list, create or revoke tokens.
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
[Route("api/auth/tokens")]
public class ApiTokensController(TaskelDbContext db, TokenLifetime lifetime) : ControllerBase
{
    public const int MaxTokensPerUser = 10;

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ApiTokenResponse>>> GetAll(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var now = DateTime.UtcNow;
        return Ok(await db.ApiTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderBy(t => t.CreatedAt)
            .Select(t => new ApiTokenResponse(t.Id, t.Name, t.CreatedAt, t.LastUsedAt, t.ExpiresAt, t.ExpiresAt <= now))
            .ToListAsync(ct));
    }

    [HttpPost]
    public async Task<ActionResult<CreatedApiTokenResponse>> Create(CreateApiTokenRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (await db.ApiTokens.CountAsync(t => t.UserId == userId, ct) >= MaxTokensPerUser)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: $"You can have at most {MaxTokensPerUser} API tokens. Revoke one first.");
        }

        var token = ApiTokens.Generate();
        var entity = new ApiToken
        {
            UserId = userId, Name = request.Name.Trim(), TokenHash = ApiTokens.Hash(token),
            ExpiresAt = await lifetime.NextExpiryAsync(ct)
        };
        db.ApiTokens.Add(entity);
        await db.SaveChangesAsync(ct);

        return Ok(new CreatedApiTokenResponse(entity.Id, entity.Name, entity.CreatedAt, entity.ExpiresAt, token));
    }

    /// <summary>
    /// Gives a token, expired or not, a whole period from now. The token stays the same, so nothing changes in the
    /// program that uses it.
    /// </summary>
    [HttpPost("{id:guid}/extend")]
    public async Task<ActionResult<ApiTokenResponse>> Extend(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var token = await db.ApiTokens.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
        if (token is null) return NotFound();
        token.ExpiresAt = await lifetime.NextExpiryAsync(ct);
        token.WarnedDays = null;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Revoked by another request in the meantime.
            return NotFound();
        }
        return Ok(new ApiTokenResponse(token.Id, token.Name, token.CreatedAt, token.LastUsedAt, token.ExpiresAt, Expired: false));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct)
    {
        var userId = User.GetUserId();
        var token = await db.ApiTokens.FirstOrDefaultAsync(t => t.Id == id && t.UserId == userId, ct);
        if (token is null) return NotFound();
        // Not a bulk delete: the audit log records the revocation from the save.
        db.ApiTokens.Remove(token);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Revoked by another request in the meantime.
            return NotFound();
        }
        return NoContent();
    }
}

/// <summary>Tells a program about the token it uses, so that it can warn before the token expires.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = ApiTokens.Scheme)]
[Route("api/auth/token")]
public class CurrentTokenController(TaskelDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CurrentTokenResponse>> Get(CancellationToken ct)
    {
        var id = Guid.Parse(User.FindFirst(ApiTokens.IdClaim)!.Value);
        var token = await db.ApiTokens.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
        // Revoked since the request came.
        return token is null ? Unauthorized() : Ok(new CurrentTokenResponse(token.ExpiresAt));
    }
}
