using Microsoft.EntityFrameworkCore;

namespace Training.Api.Features.Courses;

/// <summary>
/// A company's courses for its export. Erasing needs nothing here: they live in the company's own
/// database, which Ekin drops when the company is erased.
/// </summary>
internal sealed class CourseData(IServiceScopeFactory scopes) : IOrganizationData
{
    public async Task ExportAsync(Guid organizationId, ExportArchive archive, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Enter(organizationId);
        var database = await scope.ServiceProvider.GetRequiredService<TenantDatabases>().ForOrganizationAsync(organizationId, cancellationToken);
        if (database.Name is null)
        {
            return;
        }

        var courses = await scope.ServiceProvider.GetRequiredService<ICourseStore>().ListAsync(publishedOnly: false, cancellationToken);
        await archive.WriteJsonAsync("courses.json", courses, cancellationToken);
    }

    public Task EraseAsync(Guid organizationId, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// A person's lesson progress, in every company they belong to. Each company's rows sit in that
/// company's database, so export and erasure visit every database.
/// </summary>
internal sealed class ProgressAccountData(TenantDatabases databases) : IAccountData
{
    public async Task ExportAsync(string userId, ExportArchive archive, CancellationToken cancellationToken)
    {
        var rows = (await databases.ForEachDatabaseAsync(
            (services, token) => services.GetRequiredService<AppDbContext>().LessonProgress.IgnoreQueryFilters([TenantFilter.Name]).AsNoTracking()
                .Where(row => row.UserId == userId)
                .Select(row => new { row.OrganizationId, row.CourseId, row.LessonId, row.WatchedPercent, row.BestScore, row.Attempts, row.CompletedAt })
                .ToListAsync(token),
            cancellationToken)).SelectMany(batch => batch).ToList();
        await archive.WriteJsonAsync("lesson-progress.json", rows, cancellationToken);
    }

    public async Task EraseAsync(string userId, CancellationToken cancellationToken) =>
        await databases.ForEachDatabaseAsync(
            (services, token) => services.GetRequiredService<AppDbContext>().LessonProgress.IgnoreQueryFilters([TenantFilter.Name])
                .Where(row => row.UserId == userId)
                .ExecuteDeleteAsync(token),
            cancellationToken);
}
