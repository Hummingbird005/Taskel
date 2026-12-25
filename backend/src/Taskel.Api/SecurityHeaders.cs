namespace Taskel.Api;

/// <summary>
/// Response headers that limit what a browser does with the API's answers. The interface's files are served by the web
/// server, which sets its own (see the installation guides), and its pages carry their own content policy.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>An answer of the API is data: nothing in it is loaded or run, and no page shows it in a frame.</summary>
    public const string ContentPolicy = "default-src 'none'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        // At the end, so that an answer with a policy of its own (files) keeps it.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "same-origin";
            if (headers.ContentSecurityPolicy.Count == 0) headers.ContentSecurityPolicy = ContentPolicy;
            return Task.CompletedTask;
        });
        return next(context);
    });
}
