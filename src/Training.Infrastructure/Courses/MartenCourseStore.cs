using JasperFx;
using Marten;

namespace Training.Infrastructure.Courses;

/// <summary>
/// Names the document database of the company a request or job works for. The host implements it
/// from its tenancy: each company's courses live in the company's own database.
/// </summary>
internal interface ICompanyDocuments
{
    /// <summary>The Marten tenant id (the company database's name) of the current company.</summary>
    ValueTask<string> TenantIdAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Courses as JSON documents with Marten. The store is set up with a database per tenant on one
/// server, and the tenant id is the company database's name, so every session reads and writes
/// only that company's database: there is no shared table to filter.
/// </summary>
internal sealed class MartenCourseStore(IDocumentStore store, ICompanyDocuments company) : ICourseStore
{
    public async Task<Course?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var session = await QueryAsync(cancellationToken);
        return await session.LoadAsync<Course>(id, cancellationToken);
    }

    public async Task<IReadOnlyList<Course>> ListAsync(bool publishedOnly, CancellationToken cancellationToken)
    {
        await using var session = await QueryAsync(cancellationToken);
        var query = session.Query<Course>().AsQueryable();
        if (publishedOnly)
        {
            query = query.Where(course => course.Status == CourseStatus.Published);
        }

        return await query.OrderByDescending(course => course.UpdatedAt).Take(500).ToListAsync(cancellationToken);
    }

    public async Task<int> CountAsync(CancellationToken cancellationToken)
    {
        await using var session = await QueryAsync(cancellationToken);
        return await session.Query<Course>().CountAsync(cancellationToken);
    }

    public async Task AddAsync(Course course, CancellationToken cancellationToken)
    {
        await using var session = await OpenAsync(cancellationToken);
        session.Insert(course);
        await session.SaveChangesAsync(cancellationToken);
    }

    public async Task<CourseSaveResult> TryUpdateAsync(Course course, Guid expectedVersion, CancellationToken cancellationToken)
    {
        await using var session = await OpenAsync(cancellationToken);
        // Marten refuses the save when the stored version is no longer the one read.
        session.UpdateExpectedVersion(course, expectedVersion);
        try
        {
            await session.SaveChangesAsync(cancellationToken);
            return CourseSaveResult.Saved;
        }
        catch (ConcurrencyException)
        {
            return CourseSaveResult.Stale;
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var session = await OpenAsync(cancellationToken);
        session.Delete<Course>(id);
        await session.SaveChangesAsync(cancellationToken);
    }

    private async Task<IQuerySession> QueryAsync(CancellationToken cancellationToken) =>
        store.QuerySession(await company.TenantIdAsync(cancellationToken));

    private async Task<IDocumentSession> OpenAsync(CancellationToken cancellationToken) =>
        store.LightweightSession(await company.TenantIdAsync(cancellationToken));
}
