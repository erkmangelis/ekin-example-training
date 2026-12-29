namespace Training.Domain.Courses;

/// <summary>
/// One member's progress in one lesson: a row in the company's own database, next to its courses.
/// A relational table rather than part of the course document, because every member writes their own
/// rows at once and the report reads them across all courses.
/// </summary>
internal sealed class LessonProgress : ITenantOwned
{
    public Guid Id { get; init; }

    public Guid OrganizationId { get; set; }

    public required string UserId { get; init; }

    public Guid CourseId { get; init; }

    public Guid LessonId { get; init; }

    /// <summary>For a video: how much of it the member has watched, 0 to 100.</summary>
    public int WatchedPercent { get; set; }

    /// <summary>For a quiz: the best score so far, in percent.</summary>
    public int? BestScore { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
