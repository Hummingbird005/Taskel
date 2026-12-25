using Microsoft.AspNetCore.Mvc;
using Taskel.Api.Models;
using Taskel.Api.Services;

namespace Taskel.Api.Controllers;

/// <summary>What a manager may look at: their own department; an administrator, any.</summary>
public abstract class DepartmentController : ControllerBase
{
    /// <summary>
    /// The department a manager may look at: the one named (an administrator, any; a manager, only theirs), or the
    /// caller's own. Null when there is none.
    /// </summary>
    protected async Task<(ActionResult? Error, string? Department)> DepartmentToShowAsync(
        CurrentUser currentUser, string? department, CancellationToken ct)
    {
        var me = await currentUser.GetAsync(User, ct);
        if (me is null) return (Unauthorized(), null);
        var (user, role) = me.Value;
        if (role == UserRole.User) return (NotAManager(), null);
        var named = string.IsNullOrWhiteSpace(department) ? null : department.Trim();
        if (named is not null && role != UserRole.Admin && !TeamTasks.SameDepartment(named, user.Department)) return (OtherDepartment(), null);
        return (null, named ?? user.Department);
    }

    protected ObjectResult NotAManager() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only managers can see team workload.");

    protected ObjectResult OtherDepartment() =>
        Problem(statusCode: StatusCodes.Status403Forbidden, title: "You can only see your own department.");
}
