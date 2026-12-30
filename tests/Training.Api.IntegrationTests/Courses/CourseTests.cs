using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests.Courses;

/// <summary>Courses from draft to done: who may write them, what members see, and how progress and quizzes count.</summary>
public sealed class CourseTests(ApiFactory api)
{
    [Fact]
    public async Task An_owner_publishes_a_course_and_a_member_takes_it_without_the_answers()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var draft = await alice.Client.CreateCourseAsync(company, "Safety", CourseClient.Reading(), CourseClient.Quiz());

        var beforePublishing = await bob.Client.GetInAsync(company, $"/v1/courses/{draft.Id}");
        var published = await alice.Client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{draft.Id}/publish");
        var taken = await bob.Client.GetInAsync(company, $"/v1/courses/{draft.Id}");

        Assert.Equal(HttpStatusCode.NotFound, beforePublishing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        var body = await taken.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"answer\"", body, StringComparison.OrdinalIgnoreCase);
        var course = await taken.ReadAsync<LearnerCourse>();
        Assert.Equal(["Right", "Wrong"], course.Lessons[1].Questions[0].Options);
        Assert.Equal((0, 2, CourseState.NotStarted), (course.Progress.LessonsDone, course.Progress.LessonCount, course.Progress.State));
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Members_cannot_write_courses_or_read_drafts()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var course = await alice.Client.CreateCourseAsync(company);

        var responses = new[]
        {
            await bob.Client.PostCourseAsync(company, CourseClient.Course()),
            await bob.Client.GetInAsync(company, $"/v1/courses/{course.Id}/draft"),
            await bob.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}", CourseClient.Course("Mine now")),
            await bob.Client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{course.Id}/publish"),
            await bob.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true, dueDays = 1 }),
            await bob.Client.SendInAsync(company, HttpMethod.Delete, $"/v1/courses/{course.Id}"),
        };

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        Assert.Equal("editors_only", (await responses[0].ReadAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Empty(await (await bob.Client.GetInAsync(company, "/v1/courses")).ReadAsync<CourseCard[]>());
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task An_admin_writes_courses_like_the_owner()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var dan = await alice.JoinAsync(api, company, OrganizationRoles.Admin);

        var created = await dan.Client.PostCourseAsync(company, CourseClient.Course());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        alice.Client.Dispose();
        dan.Client.Dispose();
    }

    [Fact]
    public async Task A_course_that_is_not_ready_is_not_published_and_says_why()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.CreateCourseAsync(company, lessons: new { kind = "Video", title = "No video yet", minutes = 3 });

        var published = await alice.Client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{course.Id}/publish");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, published.StatusCode);
        var problem = await published.ReadAsync<JsonElement>();
        Assert.Equal("not_publishable", problem.GetProperty("code").GetString());
        Assert.NotEqual(0, problem.GetProperty("problems").GetArrayLength());
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Bad_lessons_are_refused_before_anything_is_saved()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();

        var unknownVideo = await alice.Client.PostCourseAsync(company, CourseClient.Course(lessons: CourseClient.Video(Guid.NewGuid())));
        var badAnswer = await alice.Client.PostCourseAsync(company, CourseClient.Course(lessons: new { kind = "Quiz", title = "Q", minutes = 1, questions = new[] { new { prompt = "?", options = (string[])["A", "B"], answer = 5 } } }));
        var badColor = await alice.Client.PostCourseAsync(company, new { title = "Colours", color = "chartreuse" });
        var readingWithQuestions = await alice.Client.PostCourseAsync(company, CourseClient.Course(lessons: new { kind = "Reading", title = "R", minutes = 1, questions = new[] { new { prompt = "?", options = (string[])["A", "B"], answer = 0 } } }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknownVideo.StatusCode);
        Assert.Equal("unknown_video", (await unknownVideo.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, badAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badColor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, readingWithQuestions.StatusCode);
        Assert.Empty(await (await alice.Client.GetInAsync(company, "/v1/courses")).ReadAsync<CourseCard[]>());
        alice.Client.Dispose();
    }

    [Fact]
    public async Task An_edit_from_an_old_version_answers_course_changed()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.CreateCourseAsync(company, "First");
        var first = new { title = "Second", lessons = new[] { CourseClient.Reading() }, version = course.Version };

        var saved = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}", first);
        var stale = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}", first with { title = "Third" });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("course_changed", (await stale.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        var current = await (await alice.Client.GetInAsync(company, $"/v1/courses/{course.Id}/draft")).ReadAsync<CourseDraft>();
        Assert.Equal("Second", current.Title);
        Assert.NotEqual(course.Version, current.Version);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task An_edit_keeps_the_progress_of_lessons_that_stay()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, "Keep", CourseClient.Reading("Stays"), CourseClient.Reading("Goes"));
        (await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();
        var kept = new { id = course.Lessons[0].Id, kind = "Reading", title = "Stays, renamed", minutes = 5, text = "Still here." };
        var current = await (await alice.Client.GetInAsync(company, $"/v1/courses/{course.Id}/draft")).ReadAsync<CourseDraft>();

        var saved = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}", new { title = "Keep", lessons = new object[] { kept, CourseClient.Reading("New") }, version = current.Version });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var taken = await (await alice.Client.GetInAsync(company, $"/v1/courses/{course.Id}")).ReadAsync<LearnerCourse>();
        Assert.Equal([true, false], taken.Lessons.Select(lesson => lesson.Done));
        Assert.Equal(course.Lessons[0].Id, taken.Lessons[0].Id);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Quizzes_are_graded_on_the_server_and_keep_the_best_score()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var course = await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Quiz(questions: 2));
        var quiz = $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/quiz";

        var failed = await (await bob.Client.PostInAsync(company, quiz, new { answers = (int[])[1, 1] })).ReadAsync<QuizResult>();
        var passed = await (await bob.Client.PostInAsync(company, quiz, new { answers = (int[])[0, 1] })).ReadAsync<QuizResult>();
        var worse = await (await bob.Client.PostInAsync(company, quiz, new { answers = (int[])[1, 1] })).ReadAsync<QuizResult>();
        // A question left unanswered counts as wrong.
        var unanswered = await (await bob.Client.PostInAsync(company, quiz, new { answers = (int[])[0] })).ReadAsync<QuizResult>();

        Assert.Equal((0, false), (failed.Score, failed.Passed));
        Assert.Equal((50, true), (passed.Score, passed.Passed));
        Assert.Equal([true, false], passed.Correct);
        Assert.Equal((0, 50, true), (worse.Score, worse.Progress.BestScore, worse.Progress.Done));
        Assert.Equal(CourseState.Completed, worse.Progress.Course.State);
        Assert.Equal([true, false], unanswered.Correct);
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Each_lesson_is_done_its_own_way()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, lessons: [CourseClient.Reading(), CourseClient.Quiz()]);

        var quizAsReading = await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[1].Id}/complete", new { });
        var readingAsQuiz = await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/quiz", new { answers = (int[])[0] });
        var unknownLesson = await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{Guid.NewGuid()}/complete", new { });
        var reading = await (await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).ReadAsync<LessonProgressResponse>();

        Assert.Equal(HttpStatusCode.Conflict, quizAsReading.StatusCode);
        Assert.Equal("wrong_lesson_kind", (await quizAsReading.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, readingAsQuiz.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownLesson.StatusCode);
        Assert.Equal((1, 50, CourseState.InProgress), (reading.Course.LessonsDone, reading.Course.Percent, reading.Course.State));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_required_course_has_a_due_date_and_stops_being_required_when_asked()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company);
        var draft = await alice.Client.CreateCourseAsync(company);

        var required = await (await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true, dueDays = 10 })).ReadAsync<CourseDraft>();
        var taken = await (await alice.Client.GetInAsync(company, $"/v1/courses/{course.Id}")).ReadAsync<LearnerCourse>();
        var released = await (await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = false })).ReadAsync<CourseDraft>();
        var draftRequired = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{draft.Id}/requirement", new { required = true, dueDays = 10 });

        Assert.Equal((true, 10), (required.Required, required.DueDays));
        Assert.NotNull(taken.DueAt);
        Assert.Equal(taken.DueAt, taken.Progress.DueAt);
        Assert.False(taken.Progress.Overdue);
        Assert.False(released.Required);
        Assert.Equal(HttpStatusCode.OK, draftRequired.StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Deleting_a_course_takes_everyones_progress_in_it()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company);
        (await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();

        var deleted = await alice.Client.SendInAsync(company, HttpMethod.Delete, $"/v1/courses/{course.Id}");
        var again = await alice.Client.GetInAsync(company, $"/v1/courses/{course.Id}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.ForOrganization(company).GetRequiredService<AppDbContext>();
        Assert.False(await db.LessonProgress.AnyAsync(TestContext.Current.CancellationToken));
        alice.Client.Dispose();
    }
}
