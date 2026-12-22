using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Taskel.Api.Auth;
using Taskel.Api.Data;
using Taskel.Api.Email;
using Taskel.Api.Directory;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>Roles and departments, for administrators.</summary>
[ApiController]
[Authorize]
[AdminOnly("Only administrators can manage users.")]
[Route("api/admin")]
public class AdminController(
    TaskelDbContext db, IOptions<AuthOptions> authOptions, AccountStatus accounts, DepartmentMoveNotifier notifier) : ControllerBase
{
    /// <summary>
    /// Marks a person as having left the organization: they can no longer sign in (password, Active Directory,
    /// Keycloak), their API tokens are revoked and their open sessions end at their next request. Like a move
    /// (<see cref="DepartmentMoves"/>), they lose every task they had, leave their groups, and their open tasks wait
    /// in their department's <b>De realocat</b> list, whose managers are told.
    /// </summary>
    [HttpPost("users/{id:guid}/leave")]
    public async Task<ActionResult<AdminUserResponse>> Leave(Guid id, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();
        if (user.Id == User.GetUserId())
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "You cannot mark yourself as having left.");
        if (authOptions.Value.IsConfiguredAdmin(user))
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "This administrator is named in the server's configuration (Auth:AdminEmails); remove them there first.");
        if (user.LeftAt is not null) return Ok(ToResponse(user));

        user.LeftAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        accounts.Forget(user.Id);
        var move = await DepartmentMoves.LeaveAsync(db, user, ct);
        await notifier.MovedAsync(db, [move], ct);
        return Ok(ToResponse(user));
    }

    /// <summary>
    /// Brings back someone who left: they can sign in again, with a fresh start. What they had before stays where it
    /// went (the department's archive and the people it was reassigned to); a task given to them again shows up.
    /// </summary>
    [HttpPost("users/{id:guid}/reactivate")]
    public async Task<ActionResult<AdminUserResponse>> Reactivate(Guid id, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();
        user.LeftAt = null;
        await db.SaveChangesAsync(ct);
        accounts.Forget(user.Id);
        return Ok(ToResponse(user));
    }

    [HttpGet("users")]
    public async Task<ActionResult<IEnumerable<AdminUserResponse>>> GetUsers(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().ToListAsync(ct);
        return Ok(users.Select(ToResponse)
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(u => u.Email, StringComparer.Ordinal));
    }

    [HttpPut("users/{id:guid}")]
    public async Task<ActionResult<AdminUserResponse>> UpdateUser(Guid id, UpdateUserRequest request, CancellationToken ct)
    {

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();

        // Stops the last administrator from locking everyone out by mistake.
        if (user.Id == User.GetUserId() && request.Role != authOptions.Value.EffectiveRole(user))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "You cannot change your own role. Ask another administrator.");
        }

        if (!authOptions.Value.IsConfiguredAdmin(user)) user.Role = request.Role;
        user.Department = string.IsNullOrWhiteSpace(request.Department) ? null : request.Department.Trim();
        await db.SaveChangesAsync(ct);
        return Ok(ToResponse(user));
    }

    private AdminUserResponse ToResponse(User user) => new(
        user.Id, user.Email, user.DisplayName ?? user.Email, authOptions.Value.EffectiveRole(user), user.Department,
        user.DirectoryId is not null, authOptions.Value.IsConfiguredAdmin(user), user.KeycloakSubject is not null, user.LeftAt);
}
