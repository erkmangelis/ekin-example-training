using System.ComponentModel.DataAnnotations;

namespace Training.Application.Courses;

/// <summary>A course as an admin writes it: all of it, every time. Lessons keep their ids, so members keep their progress.</summary>
public sealed record SaveCourseRequest : IValidatableObject
{
    [Required]
    [StringLength(Course.TitleMaxLength, MinimumLength = 3)]
    public string Title { get; init; } = "";

    [StringLength(Course.SummaryMaxLength)]
    public string Summary { get; init; } = "";

    [StringLength(Course.CategoryMaxLength)]
    public string Category { get; init; } = "";

    public CourseLevel Level { get; init; }

    public string Color { get; init; } = CourseRules.Colors[0];

    [MaxLength(Course.MaxLessons)]
    public List<LessonInput> Lessons { get; init; } = [];

    /// <summary>The version you read, for an update. When the course changed since, the update answers 409.</summary>
    public Guid? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!CourseRules.Colors.Contains(Color, StringComparer.Ordinal))
        {
            yield return new ValidationResult($"Color must be one of {string.Join(", ", CourseRules.Colors)}.", [nameof(Color)]);
        }

        var ids = Lessons.Where(lesson => lesson.Id is not null).Select(lesson => lesson.Id).ToList();
        if (ids.Count != ids.Distinct().Count())
        {
            yield return new ValidationResult("Two lessons have the same id.", [nameof(Lessons)]);
        }
    }
}

public sealed record LessonInput : IValidatableObject
{
    /// <summary>Leave out for a new lesson.</summary>
    public Guid? Id { get; init; }

    public LessonKind Kind { get; init; }

    [Required]
    [StringLength(Lesson.TitleMaxLength, MinimumLength = 1)]
    public string Title { get; init; } = "";

    [Range(1, 240)]
    public int Minutes { get; init; } = 5;

    [StringLength(Lesson.TextMaxLength)]
    public string Text { get; init; } = "";

    public Guid? MediaId { get; init; }

    [MaxLength(Lesson.MaxQuestions)]
    public List<QuestionInput> Questions { get; init; } = [];

    [Range(1, 100)]
    public int PassPercent { get; init; } = 70;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Kind != LessonKind.Video && MediaId is not null)
        {
            yield return new ValidationResult("Only a video lesson has a video.", [nameof(MediaId)]);
        }

        if (Kind != LessonKind.Quiz && Questions.Count > 0)
        {
            yield return new ValidationResult("Only a quiz has questions.", [nameof(Questions)]);
        }

        foreach (var (question, index) in Questions.Select((question, index) => (question, index)))
        {
            if (string.IsNullOrWhiteSpace(question.Prompt) || question.Prompt.Length > Lesson.PromptMaxLength)
            {
                yield return new ValidationResult($"Each question needs a prompt of up to {Lesson.PromptMaxLength} characters.", [$"Questions[{index}].Prompt"]);
            }

            if (question.Options.Count is < 2 or > Lesson.MaxOptions
                || question.Options.Any(option => string.IsNullOrWhiteSpace(option) || option.Length > Lesson.OptionMaxLength))
            {
                yield return new ValidationResult($"Each question needs 2 to {Lesson.MaxOptions} options of up to {Lesson.OptionMaxLength} characters.", [$"Questions[{index}].Options"]);
            }
            else if (question.Answer < 0 || question.Answer >= question.Options.Count)
            {
                yield return new ValidationResult("The answer must be the index of one of the options.", [$"Questions[{index}].Answer"]);
            }
        }
    }
}

public sealed record QuestionInput
{
    public Guid? Id { get; init; }

    public string Prompt { get; init; } = "";

    public List<string> Options { get; init; } = [];

    public int Answer { get; init; }
}

/// <summary>Makes a course required for every member, with days to finish it, or not.</summary>
public sealed record RequireCourseRequest : IValidatableObject
{
    public bool Required { get; init; }

    [Range(1, 365)]
    public int? DueDays { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Required && DueDays is null)
        {
            yield return new ValidationResult("A required course needs the days members have to finish it.", [nameof(DueDays)]);
        }
    }
}

public sealed record WatchRequest
{
    [Range(0, 100)]
    public int Percent { get; init; }
}

public sealed record QuizAnswersRequest
{
    [Required]
    [MaxLength(Lesson.MaxQuestions)]
    public List<int> Answers { get; init; } = [];
}

/// <summary>A course on the catalogue: what a card shows.</summary>
public sealed record CourseCard(
    Guid Id,
    string Title,
    string Summary,
    string Category,
    CourseLevel Level,
    string Color,
    CourseStatus Status,
    bool Required,
    int? DueDays,
    DateTimeOffset? DueAt,
    int LessonCount,
    int Minutes,
    DateTimeOffset UpdatedAt)
{
    internal static CourseCard From(Course course) => new(
        course.Id,
        course.Title,
        course.Summary,
        course.Category,
        course.Level,
        course.Color,
        course.Status,
        course.Required,
        course.DueDays,
        course.DueAt,
        course.Lessons.Count,
        course.Minutes,
        course.UpdatedAt);
}

/// <summary>The whole course for its editors, answers included.</summary>
public sealed record CourseDraft(
    Guid Id,
    string Title,
    string Summary,
    string Category,
    CourseLevel Level,
    string Color,
    CourseStatus Status,
    bool Required,
    int? DueDays,
    IReadOnlyList<LessonDraft> Lessons,
    IReadOnlyList<string> PublishProblems,
    DateTimeOffset UpdatedAt,
    Guid Version);

public sealed record LessonDraft(
    Guid Id,
    LessonKind Kind,
    string Title,
    int Minutes,
    string Text,
    Guid? MediaId,
    string? VideoStatus,
    IReadOnlyList<QuestionInput> Questions,
    int PassPercent);

/// <summary>A course as a member takes it: no answers, their progress in each lesson.</summary>
public sealed record LearnerCourse(
    Guid Id,
    string Title,
    string Summary,
    string Category,
    CourseLevel Level,
    string Color,
    bool Required,
    DateTimeOffset? DueAt,
    CourseProgress Progress,
    IReadOnlyList<LearnerLesson> Lessons);

public sealed record LearnerLesson(
    Guid Id,
    LessonKind Kind,
    string Title,
    int Minutes,
    string Text,
    VideoLinks? Video,
    IReadOnlyList<LearnerQuestion> Questions,
    int PassPercent,
    bool Done,
    int WatchedPercent,
    int? BestScore);

public sealed record LearnerQuestion(Guid Id, string Prompt, IReadOnlyList<string> Options);

public sealed record VideoLinks(Uri? Hls, Uri? Mp4, Uri? Poster, double? DurationSeconds, DateTimeOffset ExpiresAt);

public sealed record LessonProgressResponse(Guid LessonId, bool Done, int WatchedPercent, int? BestScore, CourseProgress Course);

public sealed record QuizResult(int Score, bool Passed, int PassPercent, IReadOnlyList<bool> Correct, LessonProgressResponse Progress);
