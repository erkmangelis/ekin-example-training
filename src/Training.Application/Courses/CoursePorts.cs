namespace Training.Application.Courses;

internal enum CourseSaveResult
{
    Saved,

    /// <summary>The course changed since it was read.</summary>
    Stale,

    NotFound,
}

/// <summary>Courses, in the document store of the company the request works for.</summary>
internal interface ICourseStore
{
    Task<Course?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Every course of the company, or only the published ones, newest change first.</summary>
    Task<IReadOnlyList<Course>> ListAsync(bool publishedOnly, CancellationToken cancellationToken);

    Task<int> CountAsync(CancellationToken cancellationToken);

    Task AddAsync(Course course, CancellationToken cancellationToken);

    /// <summary>Saves <paramref name="course"/> only if its stored version is still <paramref name="expectedVersion"/>.</summary>
    Task<CourseSaveResult> TryUpdateAsync(Course course, Guid expectedVersion, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Members' lesson progress, in the company's database.</summary>
internal interface IProgressStore
{
    /// <summary>The member's rows, of one course or of all.</summary>
    Task<List<LessonProgress>> ForUserAsync(string userId, Guid? courseId, CancellationToken cancellationToken);

    /// <summary>Every member's rows of the given courses, for the report.</summary>
    Task<List<LessonProgress>> ForCoursesAsync(IReadOnlyCollection<Guid> courseIds, CancellationToken cancellationToken);

    /// <summary>The member's row for a lesson, made (not yet saved) if there is none.</summary>
    Task<LessonProgress> GetOrAddAsync(string userId, Guid courseId, Guid lessonId, CancellationToken cancellationToken);

    /// <summary>Saves rows from <see cref="GetOrAddAsync"/>. Two first answers at once keep one row (the unique index decides).</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    Task RemoveCourseAsync(Guid courseId, CancellationToken cancellationToken);
}

/// <summary>The company's plan, as courses need it.</summary>
internal interface ICourseLimits
{
    /// <summary>The most courses the plan allows, or null for no limit.</summary>
    Task<long?> MaxCoursesAsync(CancellationToken cancellationToken);

    /// <summary>Holds the company's lock on its course count until disposed; waits for it if it is held.</summary>
    Task<IAsyncDisposable> HoldAsync(CancellationToken cancellationToken);
}

/// <summary>The company's videos: whether one is ready, and links to play it.</summary>
internal interface ICourseVideos
{
    /// <summary>The status (queued, processing, ready, failed) of each of the company's videos among <paramref name="mediaIds"/>; others are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> StatusAsync(IReadOnlyCollection<Guid> mediaIds, CancellationToken cancellationToken);

    /// <summary>Short-lived links to play a ready video, or null.</summary>
    Task<VideoLinks?> LinksAsync(Guid mediaId, CancellationToken cancellationToken);
}

/// <summary>What happens around a course outside its document: the assistant's index and members' emails.</summary>
internal interface ICourseEvents
{
    /// <summary>The course is published or changed while published: the assistant learns its lessons, and forgets <paramref name="droppedLessons"/>.</summary>
    Task PublishedAsync(Course course, IReadOnlyCollection<Guid> droppedLessons, CancellationToken cancellationToken);

    /// <summary>The course is unpublished or deleted: the assistant forgets it.</summary>
    Task WithdrawnAsync(Course course, CancellationToken cancellationToken);

    /// <summary>The course became required: members are told.</summary>
    Task RequiredAsync(Course course, CancellationToken cancellationToken);
}
