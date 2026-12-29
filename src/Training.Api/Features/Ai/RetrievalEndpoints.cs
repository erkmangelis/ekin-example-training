using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Training.Api.Features.Ai;

/// <summary>A chunk close to a query, with its note's title.</summary>
internal sealed record RetrievedChunk(Guid NoteId, string Title, string Text, double Distance);

/// <summary>
/// Finds the chunks closest in meaning to a text, among the caller's own notes only: the owner and
/// organization filters are part of every query, so a question can never be answered from someone
/// else's notes.
/// </summary>
internal sealed class NoteRetrieval(RetrievalDbContext db, IEmbeddingGenerator<string, Embedding<float>> embeddings, ITenantContext tenant)
{
    /// <param name="text">The question or text to compare with.</param>
    /// <param name="ownerId">The caller, whose notes are searched; null when notes have no owner.</param>
    /// <param name="count">Chunks to return, closest first.</param>
    /// <param name="cancellationToken">Cancels the search.</param>
    public async Task<List<RetrievedChunk>> FindAsync(string text, string? ownerId, int count, CancellationToken cancellationToken)
    {
        var query = new Vector(await embeddings.GenerateVectorAsync(text, cancellationToken: cancellationToken));
        var organizationId = tenant.OrganizationId;

        // HNSW finds the nearest chunks first and filters after, so a filter that keeps few of them
        // (one user's notes among everyone's) could leave too few. Iterative scans (pgvector 0.8) keep
        // searching the graph until enough rows pass the filter, and a wider search list (ef_search,
        // 40 by default) finds the true nearest more often. SET LOCAL lasts until the transaction ends.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL hnsw.iterative_scan = strict_order; SET LOCAL hnsw.ef_search = 100", cancellationToken);
        var chunks = db.Chunks.AsNoTracking().Where(chunk => chunk.OrganizationId == organizationId && chunk.OwnerId == ownerId);
        var rows = await chunks
            .OrderBy(chunk => chunk.Embedding.CosineDistance(query))
            .Take(count)
            .Join(db.Sources, chunk => chunk.SourceId, source => source.Id, (chunk, source) => new
            {
                NoteId = chunk.SourceId,
                source.Title,
                chunk.Text,
                Distance = chunk.Embedding.CosineDistance(query),
            })
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return [.. rows.OrderBy(row => row.Distance).Select(row => new RetrievedChunk(row.NoteId, row.Title, row.Text, row.Distance))];
    }
}

/// <summary>
/// Refills the sources from every company's published lessons and queues each one to be embedded
/// again: after changing the embedding model, and for closing gaps. Safe to run at any time.
/// </summary>
internal sealed partial class RetrievalRebuild(IServiceScopeFactory scopes, TimeProvider time, ILogger<RetrievalRebuild> logger)
{
    public async Task<int> RebuildAsync(CancellationToken cancellationToken)
    {
        var started = time.GetUtcNow();
        List<Guid> companies;
        await using (var main = scopes.CreateAsyncScope())
        {
            // Serves every company at once: organizations live in the main database, unfiltered.
            companies = await main.ServiceProvider.GetRequiredService<AppDbContext>().Organizations.AsNoTracking()
                .Where(organization => organization.DatabaseName != null)
                .Select(organization => organization.Id)
                .ToListAsync(cancellationToken);
        }

        var queued = 0;
        foreach (var organizationId in companies)
        {
            // A scope per company, entered like a job, so the course store reads that company's database.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().Enter(organizationId);
            var events = scope.ServiceProvider.GetRequiredService<ICourseEvents>();
            foreach (var course in await scope.ServiceProvider.GetRequiredService<ICourseStore>().ListAsync(publishedOnly: true, cancellationToken))
            {
                await events.PublishedAsync(course, [], cancellationToken);
                queued += course.Lessons.Count;
            }
        }

        // Sources the copy did not touch belong to lessons that no longer exist.
        await using (var cleanup = scopes.CreateAsyncScope())
        {
            await cleanup.ServiceProvider.GetRequiredService<RetrievalDbContext>().Sources
                .Where(source => source.UpdatedAt < started)
                .ExecuteDeleteAsync(cancellationToken);
        }

        LogRebuilt(logger, queued);
        return queued;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Retrieval index rebuilt: {Queued} lessons queued to be embedded")]
    private static partial void LogRebuilt(ILogger logger, int queued);
}

/// <summary>Fills an empty index once at startup (see <see cref="RetrievalOptions.IndexWhenEmpty"/>).</summary>
internal sealed partial class RetrievalStartup(IServiceScopeFactory scopes, IOptions<AiOptions> options, ILogger<RetrievalStartup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Retrieval.IndexWhenEmpty)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (await scope.ServiceProvider.GetRequiredService<RetrievalDbContext>().Sources.AnyAsync(stoppingToken))
            {
                return;
            }

            await scope.ServiceProvider.GetRequiredService<RetrievalRebuild>().RebuildAsync(stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogStartupRebuildFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Filling the empty retrieval index at startup failed; call the rebuild endpoint")]
    private static partial void LogStartupRebuildFailed(ILogger logger, Exception exception);
}

internal static class RetrievalEndpoints
{
    public static WebApplicationBuilder AddRetrieval(this WebApplicationBuilder builder)
    {
        var services = builder.Services.AddRetrievalIndexing();
        services.AddScoped<RetrievalIndexing>();
        services.AddScoped<NoteRetrieval>();
        services.AddSingleton<RetrievalRebuild>();
        services.AddHostedService<RetrievalIndexLoop>();
        services.AddHostedService<RetrievalStartup>();
        services.AddScoped<IOrganizationData, RetrievalData>();
        return builder;
    }

    /// <summary>
    /// What keeps the sources in step with the notes, and nothing more: for any process that changes
    /// notes, such as the worker running an import. The indexing loop runs in the API.
    /// </summary>
    public static IServiceCollection AddRetrievalIndexing(this IServiceCollection services)
    {
        services.AddDbContext<RetrievalDbContext>((provider, options) =>
            RetrievalDatabase.Use(options, provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));
        services.AddSingleton(new ModuleDatabase(typeof(RetrievalDbContext)));
        services.AddScoped<RetrievalProjection>();
        return services;
    }

    internal static async Task<Ok<RetrievalStatus>> StatusAsync(RetrievalDbContext db, CancellationToken cancellationToken)
    {
        var counts = await db.Sources.AsNoTracking()
            .GroupBy(source => source.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(new RetrievalStatus(
            counts.Sum(count => count.Count),
            counts.Where(count => count.Status == OutboxStatus.Pending).Sum(count => count.Count),
            counts.Where(count => count.Status == OutboxStatus.Failed).Sum(count => count.Count),
            await db.Chunks.CountAsync(cancellationToken)));
    }

    internal static async Task<Ok<int>> RebuildAsync(RetrievalRebuild rebuild, CancellationToken cancellationToken) =>
        TypedResults.Ok(await rebuild.RebuildAsync(cancellationToken));
}

/// <summary>
/// The sources and chunks copy notes, so an export needs nothing from them; deleting an organization
/// removes them, chunks with their sources.
/// </summary>
internal sealed class RetrievalData(RetrievalDbContext db) : IOrganizationData
{
    public Task ExportAsync(Guid organizationId, ExportArchive archive, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task EraseAsync(Guid organizationId, CancellationToken cancellationToken) =>
        db.Sources.Where(source => source.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken);
}
