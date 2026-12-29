using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests.Ai;

/// <summary>
/// The assistant answers from the company's published lessons only, names them, and counts against
/// the plan's monthly questions. The model is <see cref="FakeChatClient"/>, the embeddings
/// <see cref="FakeEmbeddingGenerator"/>; lessons reach the index through the background loop.
/// </summary>
public sealed class AssistantTests(ApiFactory api)
{
    /// <summary>The assistant and one question a month.</summary>
    public const string OneQuestionPlan = "one-question";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_answer_comes_from_a_published_lesson_and_names_it()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        var course = await alice.Client.PublishedCourseAsync(company, "Forklifts", CourseClient.Reading("Horn", $"Sound the {word} horn at every blind corner."));

        var answer = await AnsweredAsync(alice.Client, company, $"When do I sound the {word} horn?");

        var source = Assert.Single(answer.Sources);
        Assert.Equal((course.Id, course.Lessons[0].Id, 1), (source.CourseId, source.LessonId, source.Number));
        Assert.StartsWith("Reply:", answer.Answer, StringComparison.Ordinal);
        Assert.Contains("blind corner", source.Excerpt, StringComparison.Ordinal);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Members_ask_too_and_a_question_the_lessons_do_not_cover_uses_nothing()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var word = Unique();
        await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Spills", $"Mark every {word} spill with a cone."));
        await AnsweredAsync(bob.Client, company, $"What do I do with a {word} spill?");

        var uncovered = await AskAsync(bob.Client, company, $"{Unique()} {Unique()} {Unique()}");

        var answer = await uncovered.ReadAsync<AssistantAnswer>();
        Assert.False(answer.Found);
        Assert.Empty(answer.Sources);
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Drafts_and_unpublished_courses_never_answer()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var draftWord = Unique();
        var withdrawnWord = Unique();
        await alice.Client.CreateCourseAsync(company, lessons: CourseClient.Reading("Draft", $"The {draftWord} rule is a secret draft."));
        var withdrawn = await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Old", $"The {withdrawnWord} rule was withdrawn."));
        await AnsweredAsync(alice.Client, company, $"What is the {withdrawnWord} rule?");

        (await alice.Client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{withdrawn.Id}/unpublish")).EnsureSuccessStatusCode();

        Assert.False((await (await AskAsync(alice.Client, company, $"What is the {draftWord} rule?")).ReadAsync<AssistantAnswer>()).Found);
        Assert.False((await (await AskAsync(alice.Client, company, $"What is the {withdrawnWord} rule?")).ReadAsync<AssistantAnswer>()).Found);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Another_companys_lessons_never_answer_the_same_person()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        var second = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        await alice.Client.PublishedCourseAsync(first, lessons: CourseClient.Reading("Secret", $"The {word} vault code is private."));
        await AnsweredAsync(alice.Client, first, $"What is the {word} vault code?");

        var fromSecond = await (await AskAsync(alice.Client, second, $"What is the {word} vault code?")).ReadAsync<AssistantAnswer>();

        Assert.False(fromSecond.Found);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task The_plans_monthly_questions_stop_at_the_limit()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        await AssignPlanAsync(company, OneQuestionPlan);
        await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Gloves", $"Wear {word} gloves in the cold store."));
        await IndexedAsync(company);

        var uncovered = await AskAsync(alice.Client, company, $"{Unique()} {Unique()}");
        var first = await AskAsync(alice.Client, company, $"Which {word} gloves?");
        var second = await AskAsync(alice.Client, company, $"Which {word} gloves?");

        Assert.Equal(HttpStatusCode.OK, uncovered.StatusCode);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PaymentRequired, second.StatusCode);
        var problem = await second.ReadAsync<JsonElement>();
        Assert.Equal(("question_limit", Meters.Questions), (problem.GetProperty("code").GetString(), problem.GetProperty("meter").GetString()));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_provider_failure_answers_503_and_gives_the_question_back()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        await AssignPlanAsync(company, OneQuestionPlan);
        await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Boots", $"Steel {word} boots are required."));
        await IndexedAsync(company);

        var failed = await AskAsync(alice.Client, company, $"Which {word} boots? {FakeChatClient.FailWord}");
        var after = await AskAsync(alice.Client, company, $"Which {word} boots?");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Outsiders_and_personal_organizations_cannot_ask()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var mallory = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();

        var outsider = await AskAsync(mallory.Client, company, "What is the vault code?");
        var personal = await AskAsync(alice.Client, await alice.Client.PersonalOrganizationIdAsync(), "What is the vault code?");
        using var anonymous = api.CreateClient();
        var signedOut = await AskAsync(anonymous, company, "What is the vault code?");

        Assert.Equal(HttpStatusCode.Forbidden, outsider.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, personal.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        alice.Client.Dispose();
        mallory.Client.Dispose();
    }

    [Fact]
    public async Task Turning_the_flag_off_hides_the_assistant()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        await using var factory = api.WithWebHostBuilder(builder => builder.UseSetting($"FeatureManagement:{FeatureFlags.Ai}", "false"));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.AccessToken);

        var response = await AskAsync(client, company, "Anything?");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Admins_see_what_answers_used_and_others_cannot()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Ladders", $"Check {word} ladders before use."));
        await AnsweredAsync(alice.Client, company, $"How do I check {word} ladders?");
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var totals = (await admin.Client.GetFromJsonAsync<AiUsageTotals>("/v1/admin/ai/usage", Token))!;
        var refused = await alice.Client.GetAsync("/v1/admin/ai/usage", Token);

        var answers = Assert.Single(totals.Totals, total => total.Model == FakeChatClient.Model && total.Operation == AiOperations.Answer);
        Assert.True(answers.Calls >= 1);
        Assert.Contains(totals.Totals, total => total.Model == FakeEmbeddingGenerator.Model && total.Operation == AiOperations.Embedding);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        alice.Client.Dispose();
        admin.Client.Dispose();
    }

    [Fact]
    public async Task Rebuilding_the_index_keeps_every_published_lesson()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var word = Unique();
        await alice.Client.PublishedCourseAsync(company, lessons: CourseClient.Reading("Exits", $"Keep {word} exits clear."));
        await AnsweredAsync(alice.Client, company, $"Which {word} exits?");
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var rebuilt = await admin.Client.PostAsync("/v1/admin/ai/index/rebuild", null, Token);

        Assert.Equal(HttpStatusCode.OK, rebuilt.StatusCode);
        Assert.True(await rebuilt.ReadAsync<int>() >= 1);
        await AnsweredAsync(alice.Client, company, $"Which {word} exits?");
        alice.Client.Dispose();
        admin.Client.Dispose();
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, Guid company, string question) =>
        client.PostInAsync(company, "/v1/assistant/questions", new { question });

    /// <summary>Asks until the lesson is indexed and the assistant finds it.</summary>
    private static Task<AssistantAnswer> AnsweredAsync(HttpClient client, Guid company, string question) =>
        Eventually.HoldsAsync(
            async () =>
            {
                var response = await AskAsync(client, company, question);
                response.EnsureSuccessStatusCode();
                return await response.ReadAsync<AssistantAnswer>();
            },
            answer => answer.Found);

    /// <summary>Waits until the background loop has embedded every lesson of <paramref name="company"/>.</summary>
    private async Task IndexedAsync(Guid company) =>
        await Eventually.HoldsAsync(
            async () =>
            {
                await using var scope = api.Services.CreateAsyncScope();
                var sources = scope.ServiceProvider.GetRequiredService<RetrievalDbContext>().Sources.Where(source => source.OrganizationId == company);
                return (await sources.CountAsync(Token), await sources.CountAsync(source => source.Status == OutboxStatus.Succeeded, Token));
            },
            counts => counts.Item1 > 0 && counts.Item1 == counts.Item2);

    private async Task AssignPlanAsync(Guid company, string plan)
    {
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        (await admin.Client.PutAsJsonAsync($"/v1/admin/organizations/{company}/plan", new { planId = plan }, Token)).EnsureSuccessStatusCode();
        admin.Client.Dispose();
    }

    private static string Unique() => $"w{Guid.NewGuid():N}"[..12];
}
