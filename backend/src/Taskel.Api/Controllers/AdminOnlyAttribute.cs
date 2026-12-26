using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Taskel.Api.Models;
using Taskel.Api.Auth;

namespace Taskel.Api.Controllers;

/// <summary>
/// Lets only administrators run the action. The right is read from the database (through
/// <see cref="CurrentUser"/>) on each request, so a withdrawn one takes effect at once.
/// An API token does not open the administration, whoever it belongs to: it is made for Outlook, kept in a macro or an
/// add-in for years, and only ever needs its owner's tasks.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AdminOnlyAttribute(string refusal = "Only administrators can do this.") : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.HttpContext.User.HasClaim(c => c.Type == ApiTokens.IdClaim))
        {
            Refuse(context, "The administration needs a signed-in session: an API token cannot be used for it.");
            return;
        }
        var currentUser = context.HttpContext.RequestServices.GetRequiredService<CurrentUser>();
        var me = await currentUser.GetAsync(context.HttpContext.User, context.HttpContext.RequestAborted);
        if (me is null)
        {
            context.Result = new UnauthorizedResult();
            return;
        }
        if (!currentUser.IsAdmin(me.Value.User))
        {
            Refuse(context, refusal);
            return;
        }
        await next();
    }

    private static void Refuse(ActionExecutingContext context, string why) =>
        context.Result = new ObjectResult(new ProblemDetails { Status = StatusCodes.Status403Forbidden, Title = why })
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
}
