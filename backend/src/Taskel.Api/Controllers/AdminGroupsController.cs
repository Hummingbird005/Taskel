using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Data;
using Taskel.Api.Models;

namespace Taskel.Api.Controllers;

/// <summary>
/// Every group, for the administrators' page: they manage all the application groups, with anyone in them. What
/// <see cref="GroupsController"/> does for a manager, without its limits.
/// </summary>
[AdminOnly("Only administrators can manage every group.")]
[Route("api/admin/groups")]
[Tags("Admin")]
public class AdminGroupsController(TaskelDbContext db, CurrentUser currentUser) : GroupsController(db, currentUser)
{
    protected override async Task<(User User, UserRole Role)?> CallerAsync(CancellationToken ct) =>
        await base.CallerAsync(ct) is { } me ? (me.User, UserRole.Admin) : null;
}
