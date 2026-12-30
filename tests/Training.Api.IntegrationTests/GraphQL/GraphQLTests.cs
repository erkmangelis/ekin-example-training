using System.Net.Http.Json;
using System.Text.Json;

namespace Training.Api.IntegrationTests.GraphQL;

/// <summary>GraphQL reads the catalogue, a member's learning and the report, in the request's company, by the REST API's rules.</summary>
public sealed class GraphQLTests(ApiFactory api)
{
    private const string Catalogue = "{ courses { course { id title status required } myProgress { percent state lessonsDone } } }";

    [Fact]
    public async Task The_catalogue_carries_the_callers_progress()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, "Lifting", CourseClient.Reading("One"), CourseClient.Reading("Two"));
        (await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();

        var courses = Data(await PostAsync(alice.Client, company, Catalogue)).GetProperty("courses");

        var row = Assert.Single(courses.EnumerateArray());
        Assert.Equal(course.Id.ToString(), row.GetProperty("course").GetProperty("id").GetString());
        Assert.Equal(50, row.GetProperty("myProgress").GetProperty("percent").GetInt32());
        Assert.Equal("IN_PROGRESS", row.GetProperty("myProgress").GetProperty("state").GetString());
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Members_see_published_courses_and_admins_see_drafts_too()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        await alice.Client.PublishedCourseAsync(company, "Published");
        await alice.Client.CreateCourseAsync(company, "Draft");

        var forAlice = Titles(Data(await PostAsync(alice.Client, company, Catalogue)));
        var forBob = Titles(Data(await PostAsync(bob.Client, company, Catalogue)));

        Assert.Equal(["Draft", "Published"], forAlice.Order());
        Assert.Equal(["Published"], forBob);
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task My_learning_puts_required_courses_first()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        await alice.Client.PublishedCourseAsync(company, "Optional");
        var required = await alice.Client.PublishedCourseAsync(company, "Required");
        (await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{required.Id}/requirement", new { required = true, dueDays = 7 })).EnsureSuccessStatusCode();

        var learning = Data(await PostAsync(alice.Client, company, "{ myLearning { course { title required dueAt } } }")).GetProperty("myLearning");

        Assert.Equal(["Required", "Optional"], learning.EnumerateArray().Select(item => item.GetProperty("course").GetProperty("title").GetString()));
        Assert.NotEqual(JsonValueKind.Null, learning[0].GetProperty("course").GetProperty("dueAt").ValueKind);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task The_report_shows_everyone_to_admins_and_nothing_to_members()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var course = await alice.Client.PublishedCourseAsync(company);
        (await bob.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();
        const string Report = "{ report { completionPercent people { email role completed } } }";

        var report = Data(await PostAsync(alice.Client, company, Report)).GetProperty("report");
        var asMember = await PostAsync(bob.Client, company, Report);

        Assert.Equal(50, report.GetProperty("completionPercent").GetInt32());
        var bobRow = Assert.Single(report.GetProperty("people").EnumerateArray(), person => person.GetProperty("email").GetString() == bob.Email);
        Assert.Equal(1, bobRow.GetProperty("completed").GetInt32());
        Assert.Equal("EDITORS_ONLY", ErrorCode(asMember));
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Another_companys_courses_are_not_listed_for_the_same_person()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        var second = await alice.Client.CreateCompanyAsync();
        await alice.Client.PublishedCourseAsync(first, "Only in the first");

        var inSecond = Titles(Data(await PostAsync(alice.Client, second, Catalogue)));

        Assert.Empty(inSecond);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_personal_organization_answers_company_required()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);

        var response = await PostAsync(alice.Client, await alice.Client.PersonalOrganizationIdAsync(), Catalogue);

        Assert.Equal("COMPANY_REQUIRED", ErrorCode(response));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Answers_and_authors_are_not_in_the_schema()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();

        var response = await PostAsync(alice.Client, company, "{ courses { course { authorId lessons { questions { answer } } } } }");

        Assert.False(response.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object);
        Assert.NotEqual(0, response.GetProperty("errors").GetArrayLength());
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Introspection_is_refused_outside_development()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();

        var response = await PostAsync(alice.Client, company, "{ __schema { types { name } } }");

        Assert.True(response.TryGetProperty("errors", out _));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_query_without_a_token_is_not_authorized()
    {
        using var anonymous = api.CreateClient();

        using var response = await anonymous.PostAsJsonAsync("/graphql", new { query = Catalogue }, TestContext.Current.CancellationToken);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, Guid company, string query)
    {
        using var response = await client.SendInAsync(company, HttpMethod.Post, "/graphql", new { query });
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private static string?[] Titles(JsonElement data) =>
        [.. data.GetProperty("courses").EnumerateArray().Select(row => row.GetProperty("course").GetProperty("title").GetString())];

    private static JsonElement Data(JsonElement response) =>
        response.TryGetProperty("errors", out var errors)
            ? throw new InvalidOperationException($"GraphQL errors: {errors}")
            : response.GetProperty("data");

    private static string? ErrorCode(JsonElement response) =>
        response.GetProperty("errors")[0].GetProperty("extensions").GetProperty("code").GetString();
}
