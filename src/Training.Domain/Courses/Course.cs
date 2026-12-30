using System.Text.Json.Serialization;

namespace Training.Domain.Courses;

[JsonConverter(typeof(JsonStringEnumConverter<CourseStatus>))]
public enum CourseStatus
{
    Draft,
    Published,
}

[JsonConverter(typeof(JsonStringEnumConverter<CourseLevel>))]
public enum CourseLevel
{
    Beginner,
    Intermediate,
    Advanced,
}

[JsonConverter(typeof(JsonStringEnumConverter<LessonKind>))]
public enum LessonKind
{
    Video,
    Reading,
    Quiz,
}

/// <summary>
/// A course and its lessons, stored whole as one JSON document in the company's own database. Lessons
/// differ in shape by kind, and new kinds will come, so the course is a document rather than a set of
/// tables: adding a field or a kind needs no migration. Public, because Marten generates code for it.
/// </summary>
public sealed class Course
{
    public const int TitleMaxLength = 120;
    public const int SummaryMaxLength = 600;
    public const int CategoryMaxLength = 40;
    public const int MaxLessons = 60;

    public Guid Id { get; set; }

    public string Title { get; set; } = "";

    public string Summary { get; set; } = "";

    public string Category { get; set; } = "";

    public CourseLevel Level { get; set; }

    /// <summary>One of <see cref="CourseRules.Colors"/>, for the course's card.</summary>
    public string Color { get; set; } = CourseRules.Colors[0];

    public CourseStatus Status { get; set; }

    /// <summary>Whether every member must finish it.</summary>
    public bool Required { get; set; }

    /// <summary>Days a member has to finish a required course, counted from <see cref="RequiredSince"/>.</summary>
    public int? DueDays { get; set; }

    public DateTimeOffset? RequiredSince { get; set; }

    public List<Lesson> Lessons { get; set; } = [];

    public string AuthorId { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Marten's version: an update that read an older one is refused, so two editors never overwrite each other.</summary>
    public Guid Version { get; set; }

    public int Minutes => Lessons.Sum(lesson => lesson.Minutes);

    public DateTimeOffset? DueAt => Required && DueDays is { } days && RequiredSince is { } since ? since.AddDays(days) : null;
}

/// <summary>One lesson. Which fields mean something depends on <see cref="Kind"/>.</summary>
public sealed class Lesson
{
    public const int TitleMaxLength = 120;
    public const int TextMaxLength = 20_000;
    public const int MaxQuestions = 20;
    public const int PromptMaxLength = 300;
    public const int OptionMaxLength = 200;
    public const int MaxOptions = 6;

    public Guid Id { get; set; }

    public LessonKind Kind { get; set; }

    public string Title { get; set; } = "";

    public int Minutes { get; set; }

    /// <summary>A reading's text, or a video's description, in Markdown.</summary>
    public string Text { get; set; } = "";

    /// <summary>A video lesson's converted video (a media id).</summary>
    public Guid? MediaId { get; set; }

    public List<QuizQuestion> Questions { get; set; } = [];

    /// <summary>A quiz's pass mark, in percent.</summary>
    public int PassPercent { get; set; } = 70;
}

public sealed class QuizQuestion
{
    public Guid Id { get; set; }

    public string Prompt { get; set; } = "";

    public List<string> Options { get; set; } = [];

    /// <summary>The right option's index. Never sent to a learner.</summary>
    public int Answer { get; set; }
}
