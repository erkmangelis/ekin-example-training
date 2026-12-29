using System.Security.Claims;
using HotChocolate;
using HotChocolate.Types;

namespace Training.Api.Features.GraphQL;

// Hot Chocolate binds a type's public instance methods as fields, and only those.
#pragma warning disable CA1822

/// <summary>A course on the catalogue, with the caller's progress in it.</summary>
public sealed record CatalogueCourse(CourseCard Course, CourseProgress MyProgress);

/// <summary>One person's row of the report.</summary>
public sealed record PersonProgress(string UserId, string Name, string Email, string Role, int Completed, int Overdue, IReadOnlyList<PersonCourse> Courses);

public sealed record PersonCourse(Guid CourseId, int Percent, CourseState State, bool Overdue, DateTimeOffset? CompletedAt, DateTimeOffset? DueAt);

/// <summary>Every person against every published course.</summary>
public sealed record ProgressReport(IReadOnlyList<CourseCard> Courses, IReadOnlyList<PersonProgress> People, int CompletionPercent);

/// <summary>
/// The read side of training: the catalogue, a member's learning and the report, each shaped by the
/// client. Writes stay on the REST API, which <see cref="CourseService"/> serves too. Every field works
/// in the request's company (the X-Organization-Id header), like the REST endpoints.
/// </summary>
internal sealed class TrainingQueries
{
    /// <summary>The company's courses with the caller's progress: published ones for members, all of them for admins.</summary>
    public async Task<IReadOnlyList<CatalogueCourse>> GetCourses(CourseService service, IProgressStore progress, ITenantContext tenant, TenantDatabases databases, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        await RequireCompanyAsync(tenant, databases, cancellationToken);
        var actor = tenant.Actor(user);
        var courses = await service.CatalogueAsync(actor, cancellationToken);
        var rows = (await progress.ForUserAsync(actor.UserId, null, cancellationToken)).ToLookup(row => row.CourseId);
        return [.. courses.Select(course => new CatalogueCourse(CourseCard.From(course), service.Progress(course, rows[course.Id])))];
    }

    /// <summary>The caller's published courses in the order to take them: required and due first, then started, then the rest.</summary>
    public async Task<IReadOnlyList<CatalogueCourse>> GetMyLearning(CourseService service, ITenantContext tenant, TenantDatabases databases, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        await RequireCompanyAsync(tenant, databases, cancellationToken);
        var items = await service.MyLearningAsync(user.GetUserId(), cancellationToken);
        return [.. items
            .OrderBy(item => item.Progress.State == CourseState.Completed)
            .ThenByDescending(item => item.Course.Required)
            .ThenBy(item => item.Progress.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(item => item.Progress.State == CourseState.InProgress)
            .ThenBy(item => item.Course.Title, StringComparer.CurrentCulture)
            .Select(item => new CatalogueCourse(CourseCard.From(item.Course), item.Progress))];
    }

    /// <summary>Every member's progress in every published course. Owners and admins only.</summary>
    public async Task<ProgressReport> GetReport(CourseService service, CompanyPeople people, ITenantContext tenant, TenantDatabases databases, CancellationToken cancellationToken)
    {
        await RequireCompanyAsync(tenant, databases, cancellationToken);
        if (!tenant.CanEdit())
        {
            throw new GraphQLException(ErrorBuilder.New().SetMessage("Only the company's owners and admins can read the report.").SetCode("EDITORS_ONLY").Build());
        }

        var (courses, rows) = await service.ReportAsync(cancellationToken);
        var persons = new List<PersonProgress>();
        var done = 0;
        foreach (var person in await people.ListAsync(tenant.OrganizationId!.Value, cancellationToken))
        {
            var lines = courses.Select(course =>
            {
                var progress = service.Progress(course, rows[(person.UserId, course.Id)]);
                return new PersonCourse(course.Id, progress.Percent, progress.State, progress.Overdue, progress.CompletedAt, progress.DueAt);
            }).ToList();
            var completed = lines.Count(line => line.State == CourseState.Completed);
            done += completed;
            persons.Add(new PersonProgress(person.UserId, person.Name, person.Email, person.Role, completed, lines.Count(line => line.Overdue), lines));
        }

        var cells = courses.Count * persons.Count;
        return new ProgressReport([.. courses.Select(CourseCard.From)], persons, cells == 0 ? 0 : (int)Math.Round(100.0 * done / cells));
    }

    private static async Task RequireCompanyAsync(ITenantContext tenant, TenantDatabases databases, CancellationToken cancellationToken)
    {
        var database = tenant.OrganizationId is { } organizationId
            ? tenant.Database ?? await databases.ForOrganizationAsync(organizationId, cancellationToken)
            : TenantDatabase.Main;
        if (database.Name is null)
        {
            throw new GraphQLException(ErrorBuilder.New()
                .SetMessage("Training happens inside a company. Pick one of your companies, or create one.")
                .SetCode("COMPANY_REQUIRED")
                .Build());
        }
    }
}

/// <summary>
/// The query root: <see cref="TrainingQueries"/>'s methods are its fields. The types they return are
/// response records made for clients (CourseCard, CourseProgress and the report rows), never stored
/// documents or entities, so their fields are bound as they are; the answers to quiz questions and the
/// authors are on no record here.
/// </summary>
internal sealed class TrainingQueryType : ObjectType<TrainingQueries>
{
    protected override void Configure(IObjectTypeDescriptor<TrainingQueries> descriptor) => descriptor.Name(OperationTypeNames.Query);
}
