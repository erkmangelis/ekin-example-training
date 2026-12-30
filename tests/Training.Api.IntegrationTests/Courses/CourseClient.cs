using System.Net.Http.Json;

namespace Training.Api.IntegrationTests.Courses;

/// <summary>Companies and courses for tests, made through the API.</summary>
internal static class CourseClient
{
    public static object Reading(string title = "Read this", string text = "Keep the walkways clear and report every spill the same day.") =>
        new { kind = "Reading", title, minutes = 5, text };

    /// <summary>A quiz whose right answers are the first option of each question.</summary>
    public static object Quiz(string title = "Check", int questions = 2) =>
        new
        {
            kind = "Quiz",
            title,
            minutes = 2,
            passPercent = 50,
            questions = Enumerable.Range(1, questions).Select(index => new { prompt = $"Question {index}?", options = (string[])["Right", "Wrong"], answer = 0 }).ToArray(),
        };

    public static object Video(Guid mediaId, string title = "Watch this") => new { kind = "Video", title, minutes = 3, mediaId };

    public static object Course(string? title = null, params object[] lessons) => new
    {
        title = title ?? $"Course {Guid.NewGuid():N}",
        summary = "A course for tests.",
        category = "Safety",
        level = "Beginner",
        color = "teal",
        lessons = lessons.Length == 0 ? [Reading()] : lessons,
    };

    /// <summary>A new company of the caller's: an organization with a database of its own.</summary>
    public static async Task<Guid> CreateCompanyAsync(this HttpClient client) =>
        (await client.CreateOrganizationAsync($"Company {Guid.NewGuid():N}")).Id;

    public static Task<HttpResponseMessage> PostCourseAsync(this HttpClient client, Guid company, object course) =>
        client.PostInAsync(company, "/v1/courses", course);

    public static async Task<CourseDraft> CreateCourseAsync(this HttpClient client, Guid company, string? title = null, params object[] lessons)
    {
        var response = await client.PostCourseAsync(company, Course(title, lessons));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CourseDraft>(TestContext.Current.CancellationToken))!;
    }

    public static async Task<CourseDraft> PublishedCourseAsync(this HttpClient client, Guid company, string? title = null, params object[] lessons)
    {
        var draft = await client.CreateCourseAsync(company, title, lessons);
        (await client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{draft.Id}/publish")).EnsureSuccessStatusCode();
        return draft;
    }

    /// <summary>Invites a new user into <paramref name="company"/> with <paramref name="role"/>; they accept.</summary>
    public static async Task<TestUser> JoinAsync(this TestUser owner, ApiFactory api, Guid company, string role = OrganizationRoles.Member)
    {
        var person = await TestUsers.SignInNewUserAsync(api);
        (await person.Client.AcceptAsync(await owner.Client.InviteAsync(company, person.Email, role))).EnsureSuccessStatusCode();
        return person;
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestContext.Current.CancellationToken))!;
}
