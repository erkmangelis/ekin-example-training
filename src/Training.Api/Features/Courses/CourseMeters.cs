using Microsoft.EntityFrameworkCore;

namespace Training.Api.Features.Courses;

/// <summary>
/// Counts a meter from a company's own data, in a scope entered into the company, for Ekin's
/// <see cref="Entitlements.UsageAsync"/> (the billing page). A personal organization has no company
/// database, so it has no courses and no videos.
/// </summary>
internal abstract class CompanyMeter(IServiceScopeFactory scopes, TenantDatabases databases) : ICountedMeter
{
    public abstract string Meter { get; }

    public async Task<long> CountAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        if ((await databases.ForOrganizationAsync(organizationId, cancellationToken)).Name is null)
        {
            return 0;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Enter(organizationId);
        return await CountAsync(scope.ServiceProvider, cancellationToken);
    }

    protected abstract Task<long> CountAsync(IServiceProvider company, CancellationToken cancellationToken);
}

/// <summary><see cref="Meters.Courses"/>: courses, drafts included.</summary>
internal sealed class CourseCount(IServiceScopeFactory scopes, TenantDatabases databases) : CompanyMeter(scopes, databases)
{
    public override string Meter => Meters.Courses;

    protected override async Task<long> CountAsync(IServiceProvider company, CancellationToken cancellationToken) =>
        await company.GetRequiredService<ICourseStore>().CountAsync(cancellationToken);
}

/// <summary><see cref="Meters.VideoStorage"/>: megabytes of uploaded files, rounded up.</summary>
internal sealed class VideoStorage(IServiceScopeFactory scopes, TenantDatabases databases) : CompanyMeter(scopes, databases)
{
    public override string Meter => Meters.VideoStorage;

    protected override async Task<long> CountAsync(IServiceProvider company, CancellationToken cancellationToken) =>
        (await company.GetRequiredService<AppDbContext>().Files.SumAsync(file => file.Size, cancellationToken) + 1_048_575) / 1_048_576;
}
