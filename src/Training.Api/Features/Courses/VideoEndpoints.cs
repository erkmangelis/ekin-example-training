using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Training.Api.Features.Courses;

/// <summary>A lesson video: its conversion's status and progress.</summary>
public sealed record VideoResponse(Guid MediaId, string FileName, long Size, string Status, int Progress, string? Error, double? DurationSeconds);

/// <summary>
/// Lesson videos. Ekin's media endpoints work on the caller's own files, so one admin cannot see the
/// video another admin uploaded, and they count nothing against the plan. A video here belongs to the
/// company: any of its admins see it, and its size counts against the plan's storage.
/// </summary>
internal static class VideoEndpoints
{
    public static RouteGroupBuilder MapVideoEndpoints(this IEndpointRouteBuilder routes)
    {
        var maxSize = routes.ServiceProvider.GetRequiredService<IOptions<TrainingOptions>>().Value.MaxVideoBytes;
        var videos = routes.MapGroup("/courses/videos").WithTags("Courses").RequireOrganization().RequireAuthorization().RequireCompany().RequireEditor();
        // Past the 1 MB body limit, like Ekin's file upload; the cookie session check covers the form.
        videos.MapPost("/", UploadAsync)
            .WithMetadata(new RequestSizeLimitAttribute(maxSize + 64 * 1024))
            .WithFormOptions(multipartBodyLengthLimit: maxSize + 64 * 1024)
            .DisableAntiforgery()
            .WithName("UploadVideo")
            .WithSummary("Upload a lesson video (multipart form, field 'file'); it is converted in the background");
        videos.MapGet("/{mediaId:guid}", GetAsync).WithName("GetVideo").WithSummary("A lesson video's conversion status");
        return videos;
    }

    private static async Task<Results<Accepted<VideoResponse>, ProblemHttpResult>> UploadAsync(
        IFormFile file,
        AppDbContext db,
        CompanyVideos videos,
        Entitlements entitlements,
        IOptions<TrainingOptions> options,
        HttpContext http,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        if (file.Length > options.Value.MaxVideoBytes)
        {
            return CourseProblems.NotAVideo($"The video is larger than {options.Value.MaxVideoBytes / 1_048_576} MB.");
        }

        // Every file of the company counts, in its own database. Two uploads at the same moment can
        // both pass; the next one is refused.
        if ((await entitlements.PlanAsync(cancellationToken)).LimitFor(Meters.VideoStorage) is { } limitMegabytes
            && await db.Files.SumAsync(stored => stored.Size, cancellationToken) + file.Length > limitMegabytes * 1_048_576)
        {
            return CourseProblems.StorageLimitReached(limitMegabytes);
        }

        await using var content = file.OpenReadStream();
        var added = await videos.AddAsync(content, file.FileName, file.ContentType, user.GetUserId(), cancellationToken);
        if (added.Refusal is { } refusal)
        {
            return CourseProblems.NotAVideo(refusal);
        }

        var (asset, record) = (added.Asset!, added.File!);
        return TypedResults.Accepted(ApiVersions.PathFor(http, $"courses/videos/{asset.Id}"), Response(asset, record));
    }

    private static async Task<Results<Ok<VideoResponse>, ProblemHttpResult>> GetAsync(
        Guid mediaId, AppDbContext db, MediaDbContext media, ITenantContext tenant, CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId;
        var asset = await media.Assets.AsNoTracking().FirstOrDefaultAsync(item => item.Id == mediaId && item.OrganizationId == organizationId, cancellationToken);
        var file = asset is null ? null : await db.Files.AsNoTracking().FirstOrDefaultAsync(item => item.Id == asset.FileId, cancellationToken);
        return asset is null || file is null ? CourseProblems.VideoNotFound() : TypedResults.Ok(Response(asset, file));
    }

    private static VideoResponse Response(MediaAsset asset, StoredFile file) => new(
        asset.Id, file.FileName, file.Size, asset.Status.ToString().ToLowerInvariant(), asset.Progress, asset.Error, asset.DurationSeconds);
}

internal sealed record AddedVideo(MediaAsset? Asset, StoredFile? File, string? Refusal);

/// <summary>
/// Stores a lesson video for the company the scope has entered, through <see cref="FileProcessor"/>,
/// and queues its conversion. The upload endpoint and the sample data both add videos here.
/// </summary>
internal sealed class CompanyVideos(
    AppDbContext db, MediaDbContext media, FileProcessor processor, IJobQueue jobs, ITenantContext tenant, TimeProvider time)
{
    public async Task<AddedVideo> AddAsync(Stream content, string fileName, string contentType, string ownerId, CancellationToken cancellationToken)
    {
        var organizationId = tenant.OrganizationId ?? throw new InvalidOperationException("Enter the company before adding a video.");
        var now = time.GetUtcNow();
        var record = new StoredFile
        {
            Id = Guid.CreateVersion7(now),
            OwnerId = ownerId,
            FileName = Path.GetFileName(fileName) is { Length: > 0 and <= StoredFile.FileNameMaxLength } name ? name : "video",
            ContentType = contentType,
            Status = FileStatus.Available,
        };

        // The content type comes from the file's bytes, never from the browser.
        var rejection = await processor.ProcessAsync(record, content, alreadyStored: false, cancellationToken);
        if (rejection != Rejection.None)
        {
            return new AddedVideo(null, null, record.RejectionReason ?? "The file was refused.");
        }

        if (record.ContentType is not (FileSignatures.Mp4 or FileSignatures.QuickTime or FileSignatures.Webm or FileSignatures.Matroska))
        {
            const string Refusal = "Upload an MP4, MOV, WebM or MKV video.";
            await processor.RefuseAsync(record, Rejection.TypeNotAllowed, Refusal, alreadyStored: true, cancellationToken);
            return new AddedVideo(null, null, Refusal);
        }

        db.Files.Add(record);
        await db.SaveChangesAsync(cancellationToken);
        var asset = new MediaAsset
        {
            Id = Guid.CreateVersion7(now),
            FileId = record.Id,
            OwnerId = record.OwnerId,
            OrganizationId = organizationId,
            Status = MediaStatus.Queued,
            CreatedAt = now,
            UpdatedAt = now,
        };
        media.Assets.Add(asset);
        await media.SaveChangesAsync(cancellationToken);
        await jobs.EnqueueAsync<ProcessMediaJob, ProcessMedia>(new ProcessMedia(asset.Id, organizationId), cancellationToken);
        return new AddedVideo(asset, record, null);
    }
}
