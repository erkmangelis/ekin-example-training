namespace Training.Api.Infrastructure;

/// <summary>
/// Serves the web app built from <c>web/</c> into <c>wwwroot</c>: its files, and <c>index.html</c> for
/// every other path that is not the API's, so links such as <c>/courses/{id}</c> open the app.
/// </summary>
internal static class WebApp
{
    public static WebApplication UseWebApp(this WebApplication app)
    {
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                // Vite puts a content hash in every asset name, so they can be cached for good.
                if (context.Context.Request.Path.StartsWithSegments("/assets"))
                {
                    context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                }
            },
        });
        return app;
    }

    public static WebApplication MapWebAppFallback(this WebApplication app)
    {
        app.MapFallback(async context =>
        {
            var index = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
            if (SecurityHeaders.IsApi(context.Request.Path) || !index.Exists || !HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.SendFileAsync(index, context.RequestAborted);
        });
        return app;
    }
}
