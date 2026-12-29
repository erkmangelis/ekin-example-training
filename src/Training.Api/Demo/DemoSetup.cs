using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Training.Api.Demo;

/// <summary>
/// Wires the demo in when <c>Demo:Enabled</c> is true. Everything demo-only lives in this folder and
/// touches the app in three places: a visit endpoint that makes the sample companies for one visitor
/// (<see cref="DemoVisits"/>), a sweep that erases them when the visit runs out, and a guard that
/// keeps visitors to their sample companies (no sign-ups, no new companies, which would each be a
/// database). The training code does not know it is running a demo.
/// </summary>
internal static class DemoSetup
{
    private const string VisitRateLimit = "demo-visits";

    public static bool IsDemo(this IConfiguration configuration) => configuration.GetValue<bool>($"{DemoOptions.SectionName}:Enabled");

    public static WebApplicationBuilder AddDemo(this WebApplicationBuilder builder)
    {
        if (!builder.Configuration.IsDemo())
        {
            return builder;
        }

        var services = builder.Services;
        services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<DemoVisits>();
        services.AddHostedService<DemoSweep>();
        services.AddRateLimiter(options => options.AddPolicy(VisitRateLimit, context =>
        {
            if (!context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue.Enabled)
            {
                return RateLimitPartition.GetNoLimiter("disabled");
            }

            var perMinute = context.RequestServices.GetRequiredService<IOptions<DemoOptions>>().Value.VisitsPerMinute;
            return RateLimitPartition.GetFixedWindowLimiter(
                $"ip:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = perMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });
        }));
        return builder;
    }

    /// <summary>Refuses what the demo leaves out: sign-ups and new companies. Runs before routing.</summary>
    public static WebApplication UseDemoGuard(this WebApplication app)
    {
        if (!app.Configuration.IsDemo())
        {
            return app;
        }

        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value?.TrimEnd('/') ?? "";
            var refused = HttpMethods.IsPost(context.Request.Method) && (
                path.Equals("/v1/auth/register", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/v1/organizations", StringComparison.OrdinalIgnoreCase));
            if (!refused)
            {
                await next(context);
                return;
            }

            await TypedResults.Problem(
                "The demo has its own sample companies and people. Sign-ups and new companies are off here.",
                statusCode: StatusCodes.Status403Forbidden,
                title: "Not in the demo",
                extensions: new Dictionary<string, object?> { ["code"] = "demo_only" }).ExecuteAsync(context);
        });
        return app;
    }

    public static void MapDemoEndpoints(this IEndpointRouteBuilder v1, IConfiguration configuration)
    {
        if (!configuration.IsDemo())
        {
            return;
        }

        v1.MapPost("/demo/visits", StartAsync).AllowAnonymous().ExcludeFromDescription().RequireRateLimiting(VisitRateLimit);
    }

    private static async Task<Results<Ok<DemoVisit>, ProblemHttpResult>> StartAsync(DemoVisits visits, CancellationToken cancellationToken)
    {
        var visit = await visits.StartAsync(cancellationToken);
        if (visit is null)
        {
            return TypedResults.Problem(
                "The demo is busy right now. Try again in a few minutes.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Demo full",
                extensions: new Dictionary<string, object?> { ["code"] = "demo_full" });
        }

        return TypedResults.Ok(visit);
    }
}

/// <summary>On startup erases every demo account and company (their visits ended with the old process), then the visits that run out.</summary>
internal sealed class DemoSweep(IServiceScopeFactory scopes, TimeProvider time, ILogger<DemoSweep> logger) : ScopedBackgroundLoop(scopes, time, logger)
{
    private bool _started;

    protected override string Name => "Demo sweep";

    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override async Task RunOnceAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<DemoVisits>().SweepAsync(all: !_started, cancellationToken);
        _started = true;
    }
}
