using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Training.Api.Features.Courses;

/// <summary>The problem answers of the training endpoints. Each title and detail has an entry in Resources/Messages.resx.</summary>
internal static class CourseProblems
{
    public static ProblemHttpResult For<T>(CourseResult<T> result) => result.Outcome switch
    {
        CourseOutcome.NotFound => NotFound(),
        CourseOutcome.Stale => Problem(StatusCodes.Status409Conflict, "course_changed", "Course changed", "Someone changed this course at the same time. Reload it and try again."),
        CourseOutcome.LimitReached => Problem(
            StatusCodes.Status402PaymentRequired,
            "course_limit",
            "Plan limit reached",
            $"This company reached its plan's limit of {result.Limit ?? 0} courses. Upgrade the plan for more.",
            ("meter", Meters.Courses),
            ("limit", result.Limit)),
        CourseOutcome.NotPublishable => Problem(
            StatusCodes.Status422UnprocessableEntity,
            "not_publishable",
            "Not ready to publish",
            "The course is not ready to be taken yet: " + string.Join(" ", result.Problems),
            ("problems", result.Problems)),
        CourseOutcome.UnknownVideo => Problem(StatusCodes.Status422UnprocessableEntity, "unknown_video", "Unknown video", "A lesson names a video this company does not have."),
        CourseOutcome.WrongKind => Problem(StatusCodes.Status409Conflict, "wrong_lesson_kind", "Wrong kind of lesson", "This lesson is not done that way."),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, null),
    };

    public static ProblemHttpResult For(CourseOutcome outcome) => For(new CourseResult<object>(outcome));

    public static ProblemHttpResult NotFound() =>
        Problem(StatusCodes.Status404NotFound, "course_not_found", "Course not found", "There is no such course.");

    public static ProblemHttpResult CompanyRequired() => Problem(
        StatusCodes.Status409Conflict,
        "company_required",
        "Company required",
        "Training happens inside a company. Pick one of your companies, or create one.");

    public static ProblemHttpResult EditorsOnly() => Problem(
        StatusCodes.Status403Forbidden,
        "editors_only",
        "Admins only",
        "Only the company's owners and admins can do this.");

    public static ProblemHttpResult StorageLimitReached(long limitMegabytes) => Problem(
        StatusCodes.Status402PaymentRequired,
        "storage_limit",
        "Plan limit reached",
        $"This company reached its plan's video storage limit of {limitMegabytes} MB. Upgrade the plan for more.",
        ("meter", Meters.VideoStorage),
        ("limit", limitMegabytes));

    public static ProblemHttpResult QuestionLimitReached(long? limit) => Problem(
        StatusCodes.Status402PaymentRequired,
        "question_limit",
        "Plan limit reached",
        $"This company used its plan's {limit ?? 0} assistant questions this month. Upgrade the plan for more.",
        ("meter", Meters.Questions),
        ("limit", limit));

    public static ProblemHttpResult VideoNotFound() =>
        Problem(StatusCodes.Status404NotFound, "video_not_found", "Video not found", "There is no such video.");

    public static ProblemHttpResult NotAVideo(string reason) =>
        Problem(StatusCodes.Status422UnprocessableEntity, "not_a_video", "Not a video", reason);

    private static ProblemHttpResult Problem(int status, string code, string title, string detail, params (string Key, object? Value)[] extra)
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code };
        foreach (var (key, value) in extra)
        {
            extensions[key] = value;
        }

        return TypedResults.Problem(detail, statusCode: status, title: title, extensions: extensions);
    }
}

/// <summary>Endpoint filters for the training endpoints, which work only inside a company.</summary>
internal static class CompanyFilters
{
    /// <summary>
    /// The request's organization must have a database of its own: a company, not someone's personal
    /// organization. Goes after <see cref="TenantResolution.RequireOrganization{TBuilder}"/>.
    /// </summary>
    public static TBuilder RequireCompany<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var services = context.HttpContext.RequestServices;
            var tenant = services.GetRequiredService<ITenantContext>();
            if (tenant.OrganizationId is not { } organizationId)
            {
                return CourseProblems.CompanyRequired();
            }

            var database = tenant.Database ?? await services.GetRequiredService<TenantDatabases>().ForOrganizationAsync(organizationId, context.HttpContext.RequestAborted);
            return database.Name is null ? CourseProblems.CompanyRequired() : await next(context);
        });

    /// <summary>Only the company's owners and admins. Ekin has no endpoint filter for an organization role, so this is one.</summary>
    public static TBuilder RequireEditor<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<ITenantContext>().CanEdit()
                ? await next(context)
                : CourseProblems.EditorsOnly());

    public static bool CanEdit(this ITenantContext tenant) => tenant.Role is { } role && OrganizationRoles.CanManage(role);

    public static CourseActor Actor(this ITenantContext tenant, ClaimsPrincipal user) => new(user.GetUserId(), tenant.CanEdit());
}
