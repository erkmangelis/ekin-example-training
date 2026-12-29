namespace Training.Application.Courses;

internal enum CourseOutcome
{
    Ok,
    NotFound,

    /// <summary>The course changed since the caller read it.</summary>
    Stale,

    /// <summary>The plan allows no more courses.</summary>
    LimitReached,

    /// <summary>The course cannot be published as it is (see <see cref="CourseResult{T}.Problems"/>).</summary>
    NotPublishable,

    /// <summary>A lesson names a video the company does not have.</summary>
    UnknownVideo,

    /// <summary>The lesson is not of the kind the request is for (marking a quiz read, say).</summary>
    WrongKind,
}

internal sealed record CourseResult<T>(CourseOutcome Outcome, T? Value = default)
{
    public IReadOnlyList<string> Problems { get; init; } = [];

    public long? Limit { get; init; }

    public static implicit operator CourseResult<T>(CourseOutcome outcome) => new(outcome);
}

/// <summary>Who asks: a member, or someone who may edit courses (an owner or admin).</summary>
internal sealed record CourseActor(string UserId, bool CanEdit);

/// <summary>
/// The training use cases. Every write of a course or of progress goes through here; endpoints only
/// turn a <see cref="CourseOutcome"/> into an answer. Storage, the plan, videos and the assistant
/// stay behind ports, so this layer knows nothing of Marten, EF Core, HTTP or Ekin's features.
/// </summary>
internal sealed class CourseService(
    ICourseStore courses,
    IProgressStore progress,
    ICourseLimits limits,
    ICourseVideos videos,
    ICourseEvents events,
    TimeProvider time)
{
    public async Task<IReadOnlyList<Course>> CatalogueAsync(CourseActor actor, CancellationToken cancellationToken) =>
        await courses.ListAsync(publishedOnly: !actor.CanEdit, cancellationToken);

    public async Task<CourseResult<CourseDraft>> CreateAsync(SaveCourseRequest request, CourseActor actor, CancellationToken cancellationToken)
    {
        // Ekin's quotas count only monthly meters atomically, and courses are a running total, so the
        // count and the insert happen under the company's lock: two creates at once cannot both pass.
        var max = await limits.MaxCoursesAsync(cancellationToken);
        await using var held = max is null ? null : await limits.HoldAsync(cancellationToken);
        if (max is not null && await courses.CountAsync(cancellationToken) >= max)
        {
            return new CourseResult<CourseDraft>(CourseOutcome.LimitReached) { Limit = max };
        }

        var statuses = await videos.StatusAsync(VideoIds(request), cancellationToken);
        if (VideoIds(request).Any(id => !statuses.ContainsKey(id)))
        {
            return CourseOutcome.UnknownVideo;
        }

        var now = time.GetUtcNow();
        var course = new Course
        {
            Id = Guid.CreateVersion7(now),
            AuthorId = actor.UserId,
            Status = CourseStatus.Draft,
            CreatedAt = now,
        };
        Apply(course, request, now);
        await courses.AddAsync(course, cancellationToken);

        return new CourseResult<CourseDraft>(CourseOutcome.Ok, Draft(course, statuses));
    }

    public async Task<CourseResult<CourseDraft>> GetDraftAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await courses.FindAsync(id, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        return new CourseResult<CourseDraft>(CourseOutcome.Ok, Draft(course, await videos.StatusAsync(VideoIds(course), cancellationToken)));
    }

    public async Task<CourseResult<CourseDraft>> UpdateAsync(Guid id, SaveCourseRequest request, CancellationToken cancellationToken)
    {
        if (await courses.FindAsync(id, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        if (request.Version is { } version && version != course.Version)
        {
            return CourseOutcome.Stale;
        }

        var statuses = await videos.StatusAsync(VideoIds(request), cancellationToken);
        if (VideoIds(request).Any(mediaId => !statuses.ContainsKey(mediaId)))
        {
            return CourseOutcome.UnknownVideo;
        }

        var expected = course.Version;
        var before = course.Lessons.Select(lesson => lesson.Id).ToList();
        Apply(course, request, time.GetUtcNow());
        var dropped = before.Except(course.Lessons.Select(lesson => lesson.Id)).ToList();
        if (course.Status == CourseStatus.Published)
        {
            // Members are taking it: a change may not leave it unplayable.
            var problems = CourseRules.PublishProblems(course, mediaId => IsReady(statuses, mediaId));
            if (problems.Count > 0)
            {
                return new CourseResult<CourseDraft>(CourseOutcome.NotPublishable) { Problems = problems };
            }
        }

        var saved = await courses.TryUpdateAsync(course, expected, cancellationToken);
        if (saved != CourseSaveResult.Saved)
        {
            return saved == CourseSaveResult.Stale ? CourseOutcome.Stale : CourseOutcome.NotFound;
        }

        if (course.Status == CourseStatus.Published)
        {
            await events.PublishedAsync(course, dropped, cancellationToken);
        }

        return new CourseResult<CourseDraft>(CourseOutcome.Ok, Draft(course, statuses));
    }

    public async Task<CourseResult<CourseDraft>> PublishAsync(Guid id, bool publish, CancellationToken cancellationToken)
    {
        if (await courses.FindAsync(id, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        var statuses = await videos.StatusAsync(VideoIds(course), cancellationToken);
        if (publish)
        {
            var problems = CourseRules.PublishProblems(course, mediaId => IsReady(statuses, mediaId));
            if (problems.Count > 0)
            {
                return new CourseResult<CourseDraft>(CourseOutcome.NotPublishable) { Problems = problems };
            }
        }

        var expected = course.Version;
        var now = time.GetUtcNow();
        var goesLive = publish && course.Status == CourseStatus.Draft;
        if (goesLive && course.Required)
        {
            // Members can only start once it is published, so their days count from then.
            course.RequiredSince = now;
        }

        course.Status = publish ? CourseStatus.Published : CourseStatus.Draft;
        course.PublishedAt = publish ? course.PublishedAt ?? now : course.PublishedAt;
        course.UpdatedAt = now;
        if (await courses.TryUpdateAsync(course, expected, cancellationToken) != CourseSaveResult.Saved)
        {
            return CourseOutcome.Stale;
        }

        await (publish ? events.PublishedAsync(course, [], cancellationToken) : events.WithdrawnAsync(course, cancellationToken));
        if (goesLive && course.Required)
        {
            await events.RequiredAsync(course, cancellationToken);
        }

        return new CourseResult<CourseDraft>(CourseOutcome.Ok, Draft(course, statuses));
    }

    public async Task<CourseResult<CourseDraft>> RequireAsync(Guid id, RequireCourseRequest request, CancellationToken cancellationToken)
    {
        if (await courses.FindAsync(id, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        var expected = course.Version;
        var now = time.GetUtcNow();
        var newlyRequired = request.Required && !course.Required;
        course.Required = request.Required;
        course.DueDays = request.Required ? request.DueDays : null;
        course.RequiredSince = !request.Required ? null : newlyRequired ? now : course.RequiredSince;
        course.UpdatedAt = now;
        if (await courses.TryUpdateAsync(course, expected, cancellationToken) != CourseSaveResult.Saved)
        {
            return CourseOutcome.Stale;
        }

        // A draft's members hear of it when it is published.
        if (newlyRequired && course.Status == CourseStatus.Published)
        {
            await events.RequiredAsync(course, cancellationToken);
        }

        return new CourseResult<CourseDraft>(CourseOutcome.Ok, Draft(course, await videos.StatusAsync(VideoIds(course), cancellationToken)));
    }

    public async Task<CourseOutcome> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await courses.FindAsync(id, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        await events.WithdrawnAsync(course, cancellationToken);
        await progress.RemoveCourseAsync(id, cancellationToken);
        await courses.DeleteAsync(id, cancellationToken);
        return CourseOutcome.Ok;
    }

    /// <summary>The course as the actor takes it. Members never see drafts; editors can preview them.</summary>
    public async Task<CourseResult<LearnerCourse>> TakeAsync(Guid id, CourseActor actor, CancellationToken cancellationToken)
    {
        if (await VisibleAsync(id, actor, cancellationToken) is not { } course)
        {
            return CourseOutcome.NotFound;
        }

        var rows = await progress.ForUserAsync(actor.UserId, id, cancellationToken);
        var byLesson = rows.ToDictionary(row => row.LessonId);
        var lessons = new List<LearnerLesson>(course.Lessons.Count);
        foreach (var lesson in course.Lessons)
        {
            byLesson.TryGetValue(lesson.Id, out var row);
            var links = lesson is { Kind: LessonKind.Video, MediaId: { } media } ? await videos.LinksAsync(media, cancellationToken) : null;
            lessons.Add(new LearnerLesson(
                lesson.Id,
                lesson.Kind,
                lesson.Title,
                lesson.Minutes,
                lesson.Text,
                links,
                [.. lesson.Questions.Select(question => new LearnerQuestion(question.Id, question.Prompt, question.Options))],
                lesson.PassPercent,
                row?.CompletedAt is not null,
                row?.WatchedPercent ?? 0,
                row?.BestScore));
        }

        return new CourseResult<LearnerCourse>(CourseOutcome.Ok, new LearnerCourse(
            course.Id,
            course.Title,
            course.Summary,
            course.Category,
            course.Level,
            course.Color,
            course.Required,
            course.DueAt,
            Progress(course, rows),
            lessons));
    }

    public Task<CourseResult<LessonProgressResponse>> CompleteReadingAsync(Guid courseId, Guid lessonId, CourseActor actor, CancellationToken cancellationToken) =>
        RecordAsync(courseId, lessonId, actor, LessonKind.Reading, (_, row, now) => row.CompletedAt ??= now, cancellationToken);

    public Task<CourseResult<LessonProgressResponse>> WatchAsync(Guid courseId, Guid lessonId, int percent, CourseActor actor, CancellationToken cancellationToken) =>
        RecordAsync(courseId, lessonId, actor, LessonKind.Video, (_, row, now) =>
        {
            // Seeking back never undoes what was watched.
            row.WatchedPercent = Math.Max(row.WatchedPercent, Math.Clamp(percent, 0, 100));
            if (row.WatchedPercent >= CourseRules.VideoDonePercent)
            {
                row.CompletedAt ??= now;
            }
        }, cancellationToken);

    public async Task<CourseResult<QuizResult>> AnswerQuizAsync(Guid courseId, Guid lessonId, IReadOnlyList<int> answers, CourseActor actor, CancellationToken cancellationToken)
    {
        QuizGrade? grade = null;
        Lesson? quiz = null;
        var recorded = await RecordAsync(courseId, lessonId, actor, LessonKind.Quiz, (lesson, row, now) =>
        {
            quiz = lesson;
            grade = CourseRules.Grade(lesson, answers);
            row.Attempts++;
            row.BestScore = Math.Max(row.BestScore ?? 0, grade.Score);
            if (grade.Passed)
            {
                row.CompletedAt ??= now;
            }
        }, cancellationToken);
        return recorded.Outcome != CourseOutcome.Ok
            ? new CourseResult<QuizResult>(recorded.Outcome)
            : new CourseResult<QuizResult>(CourseOutcome.Ok, new QuizResult(grade!.Score, grade.Passed, quiz!.PassPercent, grade.Correct, recorded.Value!));
    }

    /// <summary>One member's progress in every published course: their home page.</summary>
    public async Task<IReadOnlyList<(Course Course, CourseProgress Progress)>> MyLearningAsync(string userId, CancellationToken cancellationToken)
    {
        var published = await courses.ListAsync(publishedOnly: true, cancellationToken);
        var rows = (await progress.ForUserAsync(userId, null, cancellationToken)).ToLookup(row => row.CourseId);
        return [.. published.Select(course => (course, Progress(course, rows[course.Id])))];
    }

    /// <summary>Every member's progress in every published course, for admins.</summary>
    public async Task<(IReadOnlyList<Course> Courses, ILookup<(string UserId, Guid CourseId), LessonProgress> Rows)> ReportAsync(CancellationToken cancellationToken)
    {
        var published = await courses.ListAsync(publishedOnly: true, cancellationToken);
        var rows = await progress.ForCoursesAsync([.. published.Select(course => course.Id)], cancellationToken);
        return (published, rows.ToLookup(row => (row.UserId, row.CourseId)));
    }

    public CourseProgress Progress(Course course, IEnumerable<LessonProgress> rows) =>
        CourseRules.Progress(course, rows.Select(row => new LessonProgressFacts(row.LessonId, row.CompletedAt)), time.GetUtcNow());

    private async Task<CourseResult<LessonProgressResponse>> RecordAsync(
        Guid courseId,
        Guid lessonId,
        CourseActor actor,
        LessonKind kind,
        Action<Lesson, LessonProgress, DateTimeOffset> record,
        CancellationToken cancellationToken)
    {
        if (await VisibleAsync(courseId, actor, cancellationToken) is not { } course
            || course.Lessons.FirstOrDefault(lesson => lesson.Id == lessonId) is not { } lesson)
        {
            return CourseOutcome.NotFound;
        }

        if (lesson.Kind != kind || (kind == LessonKind.Quiz && lesson.Questions.Count == 0))
        {
            return CourseOutcome.WrongKind;
        }

        var row = await progress.GetOrAddAsync(actor.UserId, courseId, lessonId, cancellationToken);
        var now = time.GetUtcNow();
        record(lesson, row, now);
        row.UpdatedAt = now;
        await progress.SaveAsync(cancellationToken);
        var rows = await progress.ForUserAsync(actor.UserId, courseId, cancellationToken);
        return new CourseResult<LessonProgressResponse>(
            CourseOutcome.Ok,
            new LessonProgressResponse(lessonId, row.CompletedAt is not null, row.WatchedPercent, row.BestScore, Progress(course, rows)));
    }

    private async Task<Course?> VisibleAsync(Guid id, CourseActor actor, CancellationToken cancellationToken) =>
        await courses.FindAsync(id, cancellationToken) is { } course && (course.Status == CourseStatus.Published || actor.CanEdit) ? course : null;

    private static void Apply(Course course, SaveCourseRequest request, DateTimeOffset now)
    {
        var existing = course.Lessons.ToDictionary(lesson => lesson.Id);
        course.Title = request.Title.Trim();
        course.Summary = request.Summary.Trim();
        course.Category = request.Category.Trim();
        course.Level = request.Level;
        course.Color = request.Color;
        course.UpdatedAt = now;
        course.Lessons = [.. request.Lessons.Select(input =>
        {
            // A lesson keeps its id (and members their progress in it) only if the course already had it.
            var id = input.Id is { } given && existing.ContainsKey(given) ? given : Guid.CreateVersion7(now);
            var questions = existing.TryGetValue(id, out var before) ? before.Questions.ToDictionary(question => question.Id) : [];
            return new Lesson
            {
                Id = id,
                Kind = input.Kind,
                Title = input.Title.Trim(),
                Minutes = input.Minutes,
                Text = input.Text.Trim(),
                MediaId = input.Kind == LessonKind.Video ? input.MediaId : null,
                PassPercent = input.PassPercent,
                Questions = input.Kind != LessonKind.Quiz ? [] : [.. input.Questions.Select(question => new QuizQuestion
                {
                    Id = question.Id is { } known && questions.ContainsKey(known) ? known : Guid.CreateVersion7(now),
                    Prompt = question.Prompt.Trim(),
                    Options = [.. question.Options.Select(option => option.Trim())],
                    Answer = question.Answer,
                })],
            };
        })];
    }

    private static CourseDraft Draft(Course course, IReadOnlyDictionary<Guid, string> statuses) => new(
        course.Id,
        course.Title,
        course.Summary,
        course.Category,
        course.Level,
        course.Color,
        course.Status,
        course.Required,
        course.DueDays,
        [.. course.Lessons.Select(lesson => new LessonDraft(
            lesson.Id,
            lesson.Kind,
            lesson.Title,
            lesson.Minutes,
            lesson.Text,
            lesson.MediaId,
            lesson.MediaId is { } media ? statuses.GetValueOrDefault(media) : null,
            [.. lesson.Questions.Select(question => new QuestionInput { Id = question.Id, Prompt = question.Prompt, Options = question.Options, Answer = question.Answer })],
            lesson.PassPercent))],
        CourseRules.PublishProblems(course, mediaId => IsReady(statuses, mediaId)),
        course.UpdatedAt,
        course.Version);

    private static bool IsReady(IReadOnlyDictionary<Guid, string> statuses, Guid mediaId) =>
        statuses.TryGetValue(mediaId, out var status) && string.Equals(status, "ready", StringComparison.Ordinal);

    private static List<Guid> VideoIds(SaveCourseRequest request) =>
        [.. request.Lessons.Where(lesson => lesson.Kind == LessonKind.Video && lesson.MediaId is not null).Select(lesson => lesson.MediaId!.Value).Distinct()];

    private static List<Guid> VideoIds(Course course) =>
        [.. course.Lessons.Where(lesson => lesson.MediaId is not null).Select(lesson => lesson.MediaId!.Value).Distinct()];
}
