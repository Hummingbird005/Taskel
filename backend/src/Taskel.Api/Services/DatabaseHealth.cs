using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Taskel.Api.Data;

namespace Taskel.Api.Services;

/// <summary>
/// Whether Taskel can work: the database answers and has every table and column this version needs.
/// Without this, a server whose database is down, or was not updated, still looks well to monitoring.
/// </summary>
public class DatabaseHealth(IServiceScopeFactory scopes) : IHealthCheck
{
    /// <summary>How long the database has to answer; past it, it counts as down.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private const string Problem = "problem";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        // Connecting to a server that accepts and then says nothing ignores the token, so the answer does not wait for
        // it: what is left behind ends on its own, at the connection's own time limit.
        var pending = await PendingMigrationsAsync(ct).WaitAsync(ct);
        return pending == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"The database lacks {pending} migrations of this version.",
                data: new Dictionary<string, object> { [Problem] = "migrations" });
    }

    /// <summary>In a scope of its own, as it can outlast the request.</summary>
    private async Task<int> PendingMigrationsAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TaskelDbContext>();
        return (await db.Database.GetPendingMigrationsAsync(ct)).Count();
    }

    /// <summary>
    /// Answers anyone, so it says only which part does not work; the reason is in the server's log.
    /// </summary>
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        if (report.Status == HealthStatus.Healthy) return context.Response.WriteAsJsonAsync(new { status = "ok" });
        var problem = report.Entries.Values.SelectMany(e => e.Data).FirstOrDefault(d => d.Key == Problem).Value ?? "database";
        return context.Response.WriteAsJsonAsync(new { status = "unavailable", problem });
    }

    /// <summary>
    /// <c>/api/health</c> for monitoring, <c>/api/health/live</c> for whatever restarts the process: a restart does not
    /// bring a database back. Both skip authentication, which reads the database for someone who is signed in.
    /// </summary>
    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/api/health", new HealthCheckOptions { ResponseWriter = WriteAsync }).ShortCircuit();
        app.MapHealthChecks("/api/health/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteAsync })
            .ShortCircuit();
    }
}
