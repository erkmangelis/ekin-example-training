namespace Training.Api.Infrastructure;

internal static class SecurityHeaders
{
    // The API returns JSON only, so the strictest policy fits. The Scalar UI and the jobs dashboard
    // need scripts and styles.
    private const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>
    /// The web app in wwwroot: its own scripts and styles only, no inline script, and videos, posters
    /// and downloads from object storage (signed links to the storage address clients use).
    /// </summary>
    private static string AppContentSecurityPolicy(string? storage)
    {
        var storageOrigin = Uri.TryCreate(storage, UriKind.Absolute, out var uri) ? $" {uri.GetLeftPart(UriPartial.Authority)}" : "";
        return $"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:{storageOrigin}; media-src 'self'{storageOrigin}; " +
            "font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
    }

    /// <summary>Adds response headers that stop browsers from sniffing, framing or leaking the API.</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=(), payment=(), usb=()";
                var path = context.Request.Path;
                if (path.StartsWithSegments("/scalar") || path.StartsWithSegments(JobsSetup.DashboardPath) || path.StartsWithSegments("/graphql"))
                {
                    // They set their own needs (the GraphQL IDE runs in Development only).
                }
                else if (IsApi(path))
                {
                    headers.ContentSecurityPolicy = ApiContentSecurityPolicy;
                }
                else
                {
                    var storage = context.RequestServices.GetService<Microsoft.Extensions.Options.IOptions<StorageOptions>>()?.Value;
                    headers.ContentSecurityPolicy = AppContentSecurityPolicy(storage?.PublicServiceUrl ?? storage?.ServiceUrl);
                }

                return Task.CompletedTask;
            });

            await next(context);
        });

    /// <summary>The API's paths; everything else is the web app's.</summary>
    public static bool IsApi(PathString path) =>
        IsVersionSegment(path) || path.StartsWithSegments("/health") || path.StartsWithSegments("/openapi")
        || path.StartsWithSegments("/media-playlists") || path.StartsWithSegments("/graphql") || path.StartsWithSegments("/tus");

    /// <summary>Any <c>/v{n}</c> path is the API's, also a version that does not exist, so it answers 404 and never the web app.</summary>
    private static bool IsVersionSegment(PathString path)
    {
        var value = path.Value;
        if (value is null || value.Length < 3 || value[1] != 'v')
        {
            return false;
        }

        var end = value.IndexOf('/', 2);
        var segment = end < 0 ? value.AsSpan(2) : value.AsSpan(2, end - 2);
        return segment.Length > 0 && int.TryParse(segment, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _);
    }
}
