using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Training.Api.Features.Courses;

/// <summary>
/// The company database of the request or job, as the Marten tenant id. Courses live only in a
/// company's own database: <see cref="CompanyFilters.RequireCompany{TBuilder}"/> answers 409 before an
/// endpoint gets here for a personal organization, which shares the main database.
/// </summary>
/// <remarks>
/// Marten's database-per-tenant mode creates a tenant's database the first time a session names it.
/// A job that entered a company just before the company was erased would bring its database back
/// empty, so the database must exist before a session opens (see docs/findings.md).
/// </remarks>
internal sealed class CompanyDocuments(ITenantContext tenant, TenantDatabases databases) : ICompanyDocuments
{
    private string? _checked;

    public async ValueTask<string> TenantIdAsync(CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId ?? throw new InvalidOperationException("Courses are read and written only inside a company.");
        var database = tenant.Database ?? await databases.ForOrganizationAsync(organizationId, cancellationToken);
        var name = database.Name ?? throw new InvalidOperationException("Courses live only in a company's own database.");
        if (_checked != name)
        {
            if (!await databases.ExistsAsync(database, cancellationToken))
            {
                throw new InvalidOperationException("The company's database is gone: the company was erased.");
            }

            _checked = name;
        }

        return name;
    }
}

/// <summary>The plan's course limit, from Ekin's entitlements.</summary>
internal sealed class CourseLimits(Entitlements entitlements, IDistributedLock locks, ITenantContext tenant) : ICourseLimits
{
    public async Task<long?> MaxCoursesAsync(CancellationToken cancellationToken) =>
        (await entitlements.PlanAsync(cancellationToken)).LimitFor(Meters.Courses);

    /// <summary>Ekin's lock never waits, so this tries again for up to ten seconds.</summary>
    public async Task<IAsyncDisposable> HoldAsync(CancellationToken cancellationToken)
    {
        var name = $"course-count:{tenant.OrganizationId}";
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await locks.TryAcquireAsync(name, cancellationToken) is { } held)
            {
                return held;
            }

            // Real time, not the injected clock: tests may stop that one.
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        throw new TimeoutException("The company's course count stayed locked.");
    }
}

/// <summary>
/// The company's videos, from Ekin's media feature. Media rows sit in the main database with the
/// organization's id on them (Ekin keeps module tables there, see docs/findings.md), so every query
/// here names the organization itself.
/// </summary>
internal sealed class CourseVideos(MediaDbContext media, MediaPlayback playback, ITenantContext tenant, IOptions<MediaOptions> options, TimeProvider time) : ICourseVideos
{
    public async Task<IReadOnlyDictionary<Guid, string>> StatusAsync(IReadOnlyCollection<Guid> mediaIds, CancellationToken cancellationToken)
    {
        if (mediaIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var organizationId = tenant.OrganizationId;
        return await media.Assets.AsNoTracking()
            .Where(asset => mediaIds.Contains(asset.Id) && asset.OrganizationId == organizationId && asset.Kind != MediaKind.Audio)
            .ToDictionaryAsync(asset => asset.Id, asset => asset.Status.ToString().ToLowerInvariant(), cancellationToken);
    }

    public async Task<VideoLinks?> LinksAsync(Guid mediaId, CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId;
        var asset = await media.Assets.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == mediaId && item.OrganizationId == organizationId && item.Status == MediaStatus.Ready && item.Kind == MediaKind.Video, cancellationToken);
        if (asset is null)
        {
            return null;
        }

        // The playlist is served by the API (its segment links are signed as it is read), so its link
        // is relative to the app; the MP4 and the poster are signed storage links.
        var hls = new Uri($"/media-playlists/{asset.Id}/master.m3u8?token={Uri.EscapeDataString(playback.CreateToken(asset.Id))}", UriKind.Relative);
        return new VideoLinks(
            hls,
            await playback.LinkAsync(asset.Id, MediaKeys.Mp4),
            await playback.LinkAsync(asset.Id, MediaKeys.Poster),
            asset.DurationSeconds,
            time.GetUtcNow().AddMinutes(options.Value.LinkMinutes));
    }
}

/// <summary>
/// What a course change means outside the course: the assistant's index (Ekin's retrieval, which
/// embeds each published lesson in the background) and the email to members when a course becomes required.
/// </summary>
internal sealed class CourseEvents(RetrievalProjection retrieval, ITenantContext tenant, IJobQueue jobs) : ICourseEvents
{
    public async Task PublishedAsync(Course course, IReadOnlyCollection<Guid> droppedLessons, CancellationToken cancellationToken)
    {
        if (droppedLessons.Count > 0)
        {
            await retrieval.RemoveAsync(droppedLessons, cancellationToken);
        }

        var indexed = course.Lessons.Where(lesson => lesson.Kind != LessonKind.Quiz && !string.IsNullOrWhiteSpace(lesson.Text)).ToList();
        await retrieval.RemoveAsync([.. course.Lessons.Except(indexed).Select(lesson => lesson.Id)], cancellationToken);
        // Organization-wide: no owner, so every member's question can find it. Quizzes stay out, so
        // the assistant cannot give away their answers.
        await retrieval.UpsertAsync(
            [.. indexed.Select(lesson => new RetrievalEntry(lesson.Id, tenant.OrganizationId, OwnerId: null, $"{course.Title}: {lesson.Title}", lesson.Text))],
            cancellationToken);
    }

    public Task WithdrawnAsync(Course course, CancellationToken cancellationToken) =>
        retrieval.RemoveAsync([.. course.Lessons.Select(lesson => lesson.Id)], cancellationToken);

    public Task RequiredAsync(Course course, CancellationToken cancellationToken) =>
        jobs.EnqueueAsync<RequiredCourseEmailJob, RequiredCourseEmail>(
            new RequiredCourseEmail(tenant.OrganizationId!.Value, course.Id, course.RequiredSince ?? DateTimeOffset.MinValue),
            cancellationToken);
}

/// <summary>A member of a company, with what the report and emails show of them.</summary>
internal sealed record CompanyPerson(string UserId, string Email, string Name, string Role, DateTimeOffset JoinedAt);

/// <summary>
/// The people of a company. Memberships, accounts and profiles live in the main database, while a
/// request inside a company talks to the company's database; this reads them in a scope of its own.
/// </summary>
internal sealed class CompanyPeople(IServiceScopeFactory scopes)
{
    public async Task<List<CompanyPerson>> ListAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.Memberships.AsNoTracking()
            .Where(membership => membership.OrganizationId == organizationId)
            .Join(db.Users, membership => membership.UserId, user => user.Id, (membership, user) => new { membership, user.Email })
            .GroupJoin(db.UserProfiles, row => row.membership.UserId, profile => profile.UserId, (row, profiles) => new { row.membership, row.Email, profiles })
            .SelectMany(row => row.profiles.DefaultIfEmpty(), (row, profile) => new
            {
                row.membership.UserId,
                row.Email,
                Name = profile == null ? null : profile.DisplayName,
                row.membership.Role,
                row.membership.JoinedAt,
            })
            .OrderBy(row => row.JoinedAt)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new CompanyPerson(row.UserId, row.Email ?? "", string.IsNullOrWhiteSpace(row.Name) ? NameFrom(row.Email) : row.Name, row.Role, row.JoinedAt))];
    }

    public async Task<string?> CompanyNameAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Organizations.AsNoTracking()
            .Where(organization => organization.Id == organizationId)
            .Select(organization => organization.Name)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static string NameFrom(string? email) => email is { } address && address.IndexOf('@', StringComparison.Ordinal) is > 0 and var at ? address[..at] : "Someone";
}
