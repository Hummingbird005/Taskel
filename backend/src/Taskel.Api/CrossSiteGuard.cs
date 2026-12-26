using Microsoft.Extensions.Primitives;
using Taskel.Api.Integrations;

namespace Taskel.Api;

/// <summary>
/// Refuses changes a page of another site asks for with the browser's session. <c>SameSite=Lax</c> already keeps the cookie
/// from other sites, but not from other applications on the organization's own domain (<c>altceva.firma.ro</c>).
/// </summary>
public static class CrossSiteGuard
{
    public static IApplicationBuilder UseCrossSiteGuard(this IApplicationBuilder app, IReadOnlyCollection<string> allowedOrigins) =>
        app.Use(async (context, next) =>
        {
            if (IsAllowed(context.Request, allowedOrigins, context.RequestServices.GetRequiredService<IntegrationSettings>()))
            {
                await next(context);
                return;
            }
            await Results.Problem(statusCode: StatusCodes.Status403Forbidden, type: "cross-site",
                title: "This request came from a page of another site.").ExecuteAsync(context);
        });

    private static bool IsAllowed(HttpRequest request, IReadOnlyCollection<string> allowedOrigins, IntegrationSettings settings)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method)) return true;
        // A token is not something the browser adds by itself.
        if (request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return true;

        var origin = request.Headers.Origin;
        if (allowedOrigins.Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase)) return true;
        // What the browser itself says, whatever a proxy did to the address. Sent over HTTPS by every current browser.
        var site = request.Headers["Sec-Fetch-Site"];
        if (!StringValues.IsNullOrEmpty(site)) return site.ToString() is "same-origin" or "none";
        // Neither: not a page in a browser.
        if (StringValues.IsNullOrEmpty(origin)) return true;
        // Without the port, which a proxy may leave out of the address it passes on.
        return Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var from)
               && (string.Equals(from.Host, request.Host.Host, StringComparison.OrdinalIgnoreCase)
                   || (Uri.TryCreate(PublicAddress.Parse(settings.Notifications.PublicUrl), UriKind.Absolute, out var here)
                       && string.Equals(from.Host, here.Host, StringComparison.OrdinalIgnoreCase)));
    }
}
