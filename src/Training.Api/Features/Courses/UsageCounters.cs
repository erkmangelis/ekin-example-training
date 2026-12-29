using Microsoft.EntityFrameworkCore;

namespace Training.Api.Features.Courses;

/// <summary>
/// Counts the meters that are not monthly (courses, video storage) for an organization's billing
/// page. Each is counted from the company's own data, in a scope entered into the company.
/// </summary>
internal sealed class UsageCounters(IServiceScopeFactory scopes, TenantDatabases databases)
{
    public async Task<long> CountAsync(string meter, Guid organizationId, CancellationToken cancellationToken)
    {
        if ((await databases.ForOrganizationAsync(organizationId, cancellationToken)).Name is null)
        {
            // A personal organization has no courses and no videos.
            return 0;
        }

        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Enter(organizationId);
        return meter switch
        {
            Meters.Courses => await scope.ServiceProvider.GetRequiredService<ICourseStore>().CountAsync(cancellationToken),
            Meters.VideoStorage => (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Files.SumAsync(file => file.Size, cancellationToken) + 1_048_575) / 1_048_576,
            _ => 0,
        };
    }
}
