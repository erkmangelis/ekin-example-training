using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests;

public sealed class IdempotencyTests(ApiFactory api) : IAsyncLifetime
{
    private HttpClient _client = null!;
    private Guid _company;

    public async ValueTask InitializeAsync()
    {
        _client = (await TestUsers.SignInNewUserAsync(api)).Client;
        _company = await _client.CreateCompanyAsync();
    }

    public ValueTask DisposeAsync()
    {
        _client.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task A_retry_with_the_same_key_replays_the_first_response_and_creates_nothing()
    {
        var key = Guid.NewGuid().ToString();
        var title = UniqueTitle();

        var first = await PostAsync(key, CourseClient.Course(title));
        var retry = await PostAsync(key, CourseClient.Course(title));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("true", retry.Headers.GetValues(IdempotencyMiddleware.ReplayedHeaderName).Single());
        Assert.False(first.Headers.Contains(IdempotencyMiddleware.ReplayedHeaderName));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal(
            await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await retry.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var courses = await (await _client.GetInAsync(_company, "/v1/courses")).ReadAsync<CourseCard[]>();
        Assert.Single(courses, course => course.Title == title);
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_answers_422()
    {
        var key = Guid.NewGuid().ToString();
        await PostAsync(key, CourseClient.Course(UniqueTitle()));

        var response = await PostAsync(key, CourseClient.Course(UniqueTitle()));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task A_retry_while_the_first_request_runs_answers_409()
    {
        var key = Guid.NewGuid().ToString();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var now = DateTimeOffset.UtcNow;
            // With a database per company, the keys of a company's requests are kept in its database.
            await scope.ServiceProvider.ForOrganization(_company).GetRequiredService<IIdempotencyStore>().TryReserveAsync(
                new IdempotencyRecord { Scope = await ScopeAsync(), Key = key, RequestHash = "running", CreatedAt = now, ExpiresAt = now.AddHours(1) },
                TestContext.Current.CancellationToken);
        }

        var response = await PostAsync(key, CourseClient.Course(UniqueTitle()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("too-long")]
    public async Task An_invalid_key_answers_400(string key)
    {
        if (key == "too-long")
        {
            key = new string('k', IdempotencyRecord.KeyMaxLength + 1);
        }

        var response = await PostAsync(key, CourseClient.Course(UniqueTitle()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Keys_belong_to_the_caller_who_sent_them()
    {
        var key = Guid.NewGuid().ToString();
        var other = await TestUsers.SignInNewUserAsync(api);
        await PostAsync(key, CourseClient.Course(UniqueTitle()));

        var otherCompany = await other.Client.CreateCompanyAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses") { Content = JsonContent.Create(CourseClient.Course(UniqueTitle())) };
        request.Headers.Add(IdempotencyMiddleware.HeaderName, key);
        request.Headers.Add(TenantResolution.HeaderName, otherCompany.ToString());
        var response = await other.Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains(IdempotencyMiddleware.ReplayedHeaderName));
    }

    [Fact]
    public async Task Keys_belong_to_one_organization()
    {
        var key = Guid.NewGuid().ToString();
        var organization = await _client.CreateOrganizationAsync();
        await PostAsync(key, CourseClient.Course(UniqueTitle()));

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses") { Content = JsonContent.Create(CourseClient.Course(UniqueTitle())) };
        request.Headers.Add(IdempotencyMiddleware.HeaderName, key);
        request.Headers.Add(TenantResolution.HeaderName, organization.Id.ToString());
        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains(IdempotencyMiddleware.ReplayedHeaderName));
    }

    private async Task<string> ScopeAsync() =>
        $"{(await _client.GetFromJsonAsync<MeResponse>("/v1/me", TestContext.Current.CancellationToken))!.Id}@{_company:N}";

    private async Task<HttpResponseMessage> PostAsync(string key, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses") { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation(IdempotencyMiddleware.HeaderName, key);
        request.Headers.Add(TenantResolution.HeaderName, _company.ToString());
        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string UniqueTitle() => $"Course {Guid.NewGuid():N}";
}
