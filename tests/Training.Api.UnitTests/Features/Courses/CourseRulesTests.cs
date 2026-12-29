namespace Training.Api.UnitTests.Features.Courses;

public sealed class CourseRulesTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_course_without_lessons_cannot_be_published()
    {
        var problems = CourseRules.PublishProblems(new Course { Title = "Empty" }, _ => true);

        Assert.Equal(["Add at least one lesson."], problems);
    }

    [Fact]
    public void Each_lesson_kind_needs_its_own_content()
    {
        var media = Guid.NewGuid();
        var course = CourseWith(
            new Lesson { Kind = LessonKind.Video, Title = "No video" },
            new Lesson { Kind = LessonKind.Video, Title = "Converting", MediaId = media },
            new Lesson { Kind = LessonKind.Reading, Title = "Blank", Text = "  " },
            new Lesson { Kind = LessonKind.Quiz, Title = "No questions" });

        var problems = CourseRules.PublishProblems(course, id => id != media);

        Assert.Equal(4, problems.Count);
        Assert.Contains("Lesson 1 needs a video.", problems);
        Assert.Contains("Lesson 2's video is still being prepared, or failed.", problems);
    }

    [Fact]
    public void A_ready_course_has_no_problems()
    {
        var media = Guid.NewGuid();
        var course = CourseWith(
            new Lesson { Kind = LessonKind.Video, Title = "Watch", MediaId = media },
            new Lesson { Kind = LessonKind.Reading, Title = "Read", Text = "Text." },
            Quiz(2));

        Assert.Empty(CourseRules.PublishProblems(course, id => id == media));
    }

    [Theory]
    [InlineData(new[] { 0, 0, 0, 0 }, 100, true)]
    [InlineData(new[] { 0, 0, 0, 1 }, 75, true)]
    [InlineData(new[] { 0, 0, 1, 1 }, 50, false)]
    [InlineData(new[] { 0 }, 25, false)]
    [InlineData(new int[0], 0, false)]
    public void A_quiz_is_graded_against_its_pass_mark(int[] answers, int score, bool passed)
    {
        var grade = CourseRules.Grade(Quiz(4), answers);

        Assert.Equal((score, passed), (grade.Score, grade.Passed));
        Assert.Equal(4, grade.Correct.Count);
    }

    [Fact]
    public void Only_a_quiz_with_questions_is_graded() =>
        Assert.Throws<ArgumentException>(() => CourseRules.Grade(new Lesson { Kind = LessonKind.Reading }, [0]));

    [Fact]
    public void Progress_counts_done_lessons_and_ignores_rows_of_removed_ones()
    {
        var course = CourseWith(new Lesson { Title = "One" }, new Lesson { Title = "Two" }, new Lesson { Title = "Three" });
        LessonProgressFacts[] rows =
        [
            new(course.Lessons[0].Id, _now.AddDays(-1)),
            new(course.Lessons[1].Id, null),
            new(Guid.NewGuid(), _now.AddDays(-2)),
        ];

        var progress = CourseRules.Progress(course, rows, _now);

        Assert.Equal((1, 3, 33, CourseState.InProgress), (progress.LessonsDone, progress.LessonCount, progress.Percent, progress.State));
        Assert.Null(progress.CompletedAt);
    }

    [Fact]
    public void A_course_is_completed_when_the_last_lesson_is_done()
    {
        var course = CourseWith(new Lesson { Title = "One" }, new Lesson { Title = "Two" });

        var progress = CourseRules.Progress(course, [new(course.Lessons[0].Id, _now.AddDays(-3)), new(course.Lessons[1].Id, _now.AddDays(-1))], _now);

        Assert.Equal((100, CourseState.Completed, _now.AddDays(-1)), (progress.Percent, progress.State, progress.CompletedAt));
    }

    [Fact]
    public void A_required_course_is_overdue_after_its_days_until_it_is_completed()
    {
        var course = CourseWith(new Lesson { Title = "One" });
        (course.Required, course.DueDays, course.RequiredSince) = (true, 14, _now.AddDays(-15));

        var late = CourseRules.Progress(course, [], _now);
        var lateButDone = CourseRules.Progress(course, [new(course.Lessons[0].Id, _now)], _now);
        var onTime = CourseRules.Progress(course, [], _now.AddDays(-2));

        Assert.Equal((true, _now.AddDays(-1)), (late.Overdue, late.DueAt));
        Assert.False(lateButDone.Overdue);
        Assert.False(onTime.Overdue);
    }

    private static Course CourseWith(params Lesson[] lessons)
    {
        foreach (var lesson in lessons)
        {
            lesson.Id = Guid.NewGuid();
        }

        return new Course { Id = Guid.NewGuid(), Title = "Course", Lessons = [.. lessons] };
    }

    private static Lesson Quiz(int questions) => new()
    {
        Id = Guid.NewGuid(),
        Kind = LessonKind.Quiz,
        Title = "Quiz",
        PassPercent = 70,
        Questions = [.. Enumerable.Range(0, questions).Select(index => new QuizQuestion { Id = Guid.NewGuid(), Prompt = $"Q{index}?", Options = ["Right", "Wrong"], Answer = 0 })],
    };
}
