namespace Attendance.Api.Middleware;

/// <summary>
/// Sends the security headers of spec §2.6 on every API response: CSP, X-Content-Type-Options, Referrer-Policy and
/// X-Frame-Options. The browser normally reaches the API only through the Next.js BFF, which sends its own; these
/// cover anyone who calls the API directly, and any file it serves.
/// </summary>
/// <remarks>
/// The API serves JSON and file downloads, never a page, so its CSP allows nothing. The Development-only Swagger UI
/// and Hangfire dashboard are pages with scripts, so they get every header but the CSP.
/// </remarks>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy =
        "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    private static readonly PathString[] DevelopmentPages = ["/swagger", "/hangfire"];

    public Task InvokeAsync(HttpContext context)
    {
        var isDevelopmentPage = DevelopmentPages.Any(page => context.Request.Path.StartsWithSegments(page));

        // Set when the response starts: the exception handler clears headers before writing an error response.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            if (!isDevelopmentPage)
            {
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
            }

            return Task.CompletedTask;
        });

        return next(context);
    }
}
