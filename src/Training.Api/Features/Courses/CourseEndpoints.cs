using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Training.Api.Features.Courses;

/// <summary>
/// The training REST API: writes, and a course as a member takes it. The catalogue, a member's
/// learning and the report are read through GraphQL (<c>/graphql</c>, see <see cref="TrainingQueries"/>).
/// </summary>
internal static class CourseEndpoints
{
    public static RouteGroupBuilder MapCourseEndpoints(this IEndpointRouteBuilder routes)
    {
        var courses = routes.MapGroup("/courses").WithTags("Courses").RequireOrganization().RequireAuthorization().RequireCompany();
        var editors = courses.MapGroup("").RequireEditor();
        editors.MapPost("/", CreateAsync).WithIdempotency().WithName("CreateCourse").WithSummary("Create a draft course (owners and admins)");
        editors.MapGet("/{id:guid}/draft", DraftAsync).WithName("GetCourseDraft").WithSummary("Get a course with its answers, for editing");
        editors.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateCourse").WithSummary("Replace a course's details and lessons; send the version you read");
        editors.MapPost("/{id:guid}/publish", PublishAsync).WithName("PublishCourse").WithSummary("Publish a course, so members can take it");
        editors.MapPost("/{id:guid}/unpublish", UnpublishAsync).WithName("UnpublishCourse").WithSummary("Take a course back to draft");
        editors.MapPut("/{id:guid}/requirement", RequireAsync).WithName("RequireCourse").WithSummary("Make a course required for everyone, with days to finish it, or not");
        editors.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteCourse").WithSummary("Delete a course and everyone's progress in it");

        courses.MapGet("/", CatalogueAsync).WithName("ListCourses").WithSummary("The company's courses: published ones, and drafts too for owners and admins (GraphQL adds progress)");
        courses.MapGet("/{id:guid}", TakeAsync).WithName("TakeCourse").WithSummary("A course as a member takes it: lessons without answers, video links and progress");
        var lessons = courses.MapGroup("/{id:guid}/lessons/{lessonId:guid}");
        lessons.MapPost("/complete", CompleteAsync).WithName("CompleteReading").WithSummary("Mark a reading done");
        lessons.MapPost("/watch", WatchAsync).WithName("RecordWatching").WithSummary("Record how much of a video lesson was watched");
        lessons.MapPost("/quiz", QuizAsync).WithName("AnswerQuiz").WithSummary("Answer a quiz; it is graded on the server");
        return courses;
    }

    private static async Task<Results<Created<CourseDraft>, ProblemHttpResult>> CreateAsync(
        SaveCourseRequest request, CourseService service, ITenantContext tenant, ClaimsPrincipal user, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, tenant.Actor(user), cancellationToken);
        return result.Outcome == CourseOutcome.Ok
            ? TypedResults.Created(ApiVersions.PathFor(http, $"courses/{result.Value!.Id}"), result.Value)
            : CourseProblems.For(result);
    }

    private static async Task<Results<Ok<CourseDraft>, ProblemHttpResult>> DraftAsync(Guid id, CourseService service, CancellationToken cancellationToken) =>
        Answer(await service.GetDraftAsync(id, cancellationToken));

    private static async Task<Results<Ok<CourseDraft>, ProblemHttpResult>> UpdateAsync(Guid id, SaveCourseRequest request, CourseService service, CancellationToken cancellationToken) =>
        Answer(await service.UpdateAsync(id, request, cancellationToken));

    private static async Task<Results<Ok<CourseDraft>, ProblemHttpResult>> PublishAsync(Guid id, CourseService service, CancellationToken cancellationToken) =>
        Answer(await service.PublishAsync(id, publish: true, cancellationToken));

    private static async Task<Results<Ok<CourseDraft>, ProblemHttpResult>> UnpublishAsync(Guid id, CourseService service, CancellationToken cancellationToken) =>
        Answer(await service.PublishAsync(id, publish: false, cancellationToken));

    private static async Task<Results<Ok<CourseDraft>, ProblemHttpResult>> RequireAsync(Guid id, RequireCourseRequest request, CourseService service, CancellationToken cancellationToken) =>
        Answer(await service.RequireAsync(id, request, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(Guid id, CourseService service, CancellationToken cancellationToken)
    {
        var outcome = await service.DeleteAsync(id, cancellationToken);
        return outcome == CourseOutcome.Ok ? TypedResults.NoContent() : CourseProblems.For(outcome);
    }

    private static async Task<Ok<CourseCard[]>> CatalogueAsync(CourseService service, ITenantContext tenant, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        TypedResults.Ok((await service.CatalogueAsync(tenant.Actor(user), cancellationToken)).Select(CourseCard.From).ToArray());

    private static async Task<Results<Ok<LearnerCourse>, ProblemHttpResult>> TakeAsync(
        Guid id, CourseService service, ITenantContext tenant, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        Answer(await service.TakeAsync(id, tenant.Actor(user), cancellationToken));

    private static async Task<Results<Ok<LessonProgressResponse>, ProblemHttpResult>> CompleteAsync(
        Guid id, Guid lessonId, CourseService service, ITenantContext tenant, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        Answer(await service.CompleteReadingAsync(id, lessonId, tenant.Actor(user), cancellationToken));

    private static async Task<Results<Ok<LessonProgressResponse>, ProblemHttpResult>> WatchAsync(
        Guid id, Guid lessonId, WatchRequest request, CourseService service, ITenantContext tenant, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        Answer(await service.WatchAsync(id, lessonId, request.Percent, tenant.Actor(user), cancellationToken));

    private static async Task<Results<Ok<QuizResult>, ProblemHttpResult>> QuizAsync(
        Guid id, Guid lessonId, QuizAnswersRequest request, CourseService service, ITenantContext tenant, ClaimsPrincipal user, CancellationToken cancellationToken) =>
        Answer(await service.AnswerQuizAsync(id, lessonId, request.Answers, tenant.Actor(user), cancellationToken));

    private static Results<Ok<T>, ProblemHttpResult> Answer<T>(CourseResult<T> result) =>
        result.Outcome == CourseOutcome.Ok ? TypedResults.Ok(result.Value!) : CourseProblems.For(result);
}
