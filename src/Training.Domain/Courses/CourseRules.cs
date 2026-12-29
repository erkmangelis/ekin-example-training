using System.Text.Json.Serialization;

namespace Training.Domain.Courses;

[JsonConverter(typeof(JsonStringEnumConverter<CourseState>))]
public enum CourseState
{
    NotStarted,
    InProgress,
    Completed,
}

/// <summary>A course's progress for one member, worked out from their lesson rows.</summary>
public sealed record CourseProgress(int LessonsDone, int LessonCount, int Percent, CourseState State, DateTimeOffset? CompletedAt, DateTimeOffset? DueAt, bool Overdue);

/// <summary>A graded quiz attempt: the score, whether it passed, and which answers were right.</summary>
public sealed record QuizGrade(int Score, bool Passed, IReadOnlyList<bool> Correct);

/// <summary>
/// The training rules, as pure functions with unit tests: what a course needs before it can be
/// published, how a quiz is graded, when a lesson counts as done and how far a member is.
/// </summary>
public static class CourseRules
{
    /// <summary>Watched this much of a video, it counts as done: the credits and the last seconds do not matter.</summary>
    public const int VideoDonePercent = 90;

    public static readonly string[] Colors = ["indigo", "teal", "amber", "rose", "sky", "violet", "emerald", "slate"];

    /// <summary>Why the course cannot be published yet, or an empty list when it can.</summary>
    /// <param name="course">The course.</param>
    /// <param name="mediaReady">Whether a media id names a video that finished converting.</param>
    public static IReadOnlyList<string> PublishProblems(Course course, Func<Guid, bool> mediaReady)
    {
        var problems = new List<string>();
        if (course.Lessons.Count == 0)
        {
            problems.Add("Add at least one lesson.");
        }

        foreach (var (lesson, index) in course.Lessons.Select((lesson, index) => (lesson, index + 1)))
        {
            switch (lesson.Kind)
            {
                case LessonKind.Video when lesson.MediaId is null:
                    problems.Add($"Lesson {index} needs a video.");
                    break;
                case LessonKind.Video when !mediaReady(lesson.MediaId!.Value):
                    problems.Add($"Lesson {index}'s video is still being prepared, or failed.");
                    break;
                case LessonKind.Reading when string.IsNullOrWhiteSpace(lesson.Text):
                    problems.Add($"Lesson {index} needs some text.");
                    break;
                case LessonKind.Quiz when lesson.Questions.Count == 0:
                    problems.Add($"Lesson {index} needs at least one question.");
                    break;
            }
        }

        return problems;
    }

    /// <summary>Whether a question is well formed: two or more options, and the answer one of them.</summary>
    public static bool IsValid(QuizQuestion question) =>
        question.Options.Count is >= 2 and <= Lesson.MaxOptions && question.Answer >= 0 && question.Answer < question.Options.Count;

    /// <summary>Grades <paramref name="answers"/> (one option index per question, in order) against the quiz.</summary>
    public static QuizGrade Grade(Lesson quiz, IReadOnlyList<int> answers)
    {
        if (quiz.Kind != LessonKind.Quiz || quiz.Questions.Count == 0)
        {
            throw new ArgumentException("Only a quiz with questions can be graded.", nameof(quiz));
        }

        var correct = quiz.Questions.Select((question, index) => index < answers.Count && answers[index] == question.Answer).ToList();
        var score = (int)Math.Round(100.0 * correct.Count(right => right) / quiz.Questions.Count, MidpointRounding.AwayFromZero);
        return new QuizGrade(score, score >= quiz.PassPercent, correct);
    }

    /// <summary>A course's progress from the member's rows for it (rows of lessons no longer in the course are ignored).</summary>
    public static CourseProgress Progress(Course course, IEnumerable<LessonProgressFacts> rows, DateTimeOffset now)
    {
        var lessonIds = course.Lessons.Select(lesson => lesson.Id).ToHashSet();
        var relevant = rows.Where(row => lessonIds.Contains(row.LessonId)).ToList();
        var done = relevant.Where(row => row.CompletedAt is not null).ToList();
        var count = course.Lessons.Count;
        var percent = count == 0 ? 0 : (int)Math.Floor(100.0 * done.Count / count);
        var state = count > 0 && done.Count == count ? CourseState.Completed
            : relevant.Count > 0 ? CourseState.InProgress
            : CourseState.NotStarted;
        var completedAt = state == CourseState.Completed ? done.Max(row => row.CompletedAt) : null;
        var dueAt = course.DueAt;
        var overdue = state != CourseState.Completed && dueAt is { } due && now > due;
        return new CourseProgress(done.Count, count, percent, state, completedAt, dueAt, overdue);
    }
}

/// <summary>What <see cref="CourseRules.Progress"/> needs of a lesson row.</summary>
public sealed record LessonProgressFacts(Guid LessonId, DateTimeOffset? CompletedAt);
