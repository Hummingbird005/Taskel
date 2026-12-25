using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Taskel.Api.Data;
using Taskel.Api.Email;

namespace Taskel.Api.Controllers;

/// <summary>
/// Everything the action changes is kept, or none of it when it fails or answers with an error: it runs in one
/// transaction. With <see cref="Task"/>, also one
/// at a time for that task (see <see cref="TaskLocks"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AtomicAttribute : Attribute, IAsyncActionFilter
{
    /// <summary>The action's argument with the id of the task it changes.</summary>
    public string? Task { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var services = context.HttpContext.RequestServices;
        var db = services.GetRequiredService<TaskelDbContext>();
        var ct = context.HttpContext.RequestAborted;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (Task is not null) await db.LockTasksAsync([(Guid)context.ActionArguments[Task]!], ct);
        var done = await next();
        // Not committed: undone when the transaction is disposed.
        if (done.Exception is not null && !done.ExceptionHandled) return;
        // Neither is what an action changed before it refused.
        if (done.Result is IStatusCodeActionResult { StatusCode: >= 400 }) return;
        // The action is done: closing the page now must not undo it.
        await transaction.CommitAsync(CancellationToken.None);
        // Its notifications can be seen only from now on.
        services.GetRequiredService<NotificationQueue>().Wake();
    }
}

/// <summary>
/// Someone else changed the same thing at the same moment: nothing was saved, and the client is told to read it again
/// (409, with <see cref="ProblemType"/>).
/// </summary>
public sealed class ChangedMeanwhileFilter : IExceptionFilter
{
    public const string ProblemType = "changed-meanwhile";
    public const string Title = "This was changed by someone else in the meantime: read it again.";

    public void OnException(ExceptionContext context)
    {
        if (!IsConflict(context.Exception)) return;
        context.Result = new ObjectResult(new ProblemDetails { Status = StatusCodes.Status409Conflict, Type = ProblemType, Title = Title })
        {
            StatusCode = StatusCodes.Status409Conflict
        };
        context.ExceptionHandled = true;
    }

    private static bool IsConflict(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is DbUpdateConcurrencyException or PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected }) return true;
        }
        return false;
    }
}
