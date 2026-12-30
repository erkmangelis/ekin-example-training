using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Training.Api.IntegrationTests;

public sealed class LocalizationTests(ApiFactory api) : IAsyncLifetime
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
    public async Task Validation_errors_are_in_the_language_the_caller_asks_for()
    {
        var response = await PostInvalidCourseAsync("tr-TR,tr;q=0.9,en;q=0.5");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        // tr-TR falls back to tr; the header says which language the body is in.
        Assert.Equal("tr", Assert.Single(response.Content.Headers.ContentLanguage));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Bir veya daha fazla doğrulama hatası oluştu.", problem.GetProperty("title").GetString());
        Assert.Equal("Title alanı zorunludur.", problem.GetProperty("errors").GetProperty("Title")[0].GetString());
    }

    [Fact]
    public async Task The_course_rules_are_translated_with_their_values()
    {
        // .NET runs a course's own rules only once its lessons are valid, so each mistake gets a request.
        var color = await ErrorsAsync(new { title = "Course", color = "orange" });
        var video = await ErrorsAsync(new { title = "Course", lessons = new[] { new { kind = "Reading", title = "R", mediaId = Guid.NewGuid() } } });

        Assert.Equal("Renk şunlardan biri olmalı: indigo, teal, amber, rose, sky, violet, emerald, slate.", color.GetProperty("Color")[0].GetString());
        Assert.Equal("Yalnızca video dersinin videosu olur.", video.GetProperty("Lessons[0].MediaId")[0].GetString());
    }

    private async Task<JsonElement> ErrorsAsync(object course)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses") { Content = JsonContent.Create(course) };
        request.Headers.Add("X-Organization-Id", _company.ToString());
        request.Headers.AcceptLanguage.ParseAdd("tr");
        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("errors");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("de-DE")]
    public async Task Callers_without_a_supported_language_get_english(string? acceptLanguage)
    {
        var response = await PostInvalidCourseAsync(acceptLanguage);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Equal("The Title field is required.", problem.GetProperty("errors").GetProperty("Title")[0].GetString());
    }

    [Fact]
    public async Task Problems_the_framework_writes_are_translated_too()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/organizations/{Guid.NewGuid()}");
        request.Headers.AcceptLanguage.ParseAdd("tr");

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Bulunamadı", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task The_apps_own_problems_are_translated()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/courses/{Guid.NewGuid()}");
        request.Headers.Add(TenantResolution.HeaderName, _company.ToString());
        request.Headers.AcceptLanguage.ParseAdd("tr");

        var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("Eğitim bulunamadı", problem.GetProperty("title").GetString());
        Assert.Equal("course_not_found", problem.GetProperty("code").GetString());
    }

    private async Task<HttpResponseMessage> PostInvalidCourseAsync(string? acceptLanguage)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses") { Content = JsonContent.Create(new { title = "" }) };
        request.Headers.Add(TenantResolution.HeaderName, _company.ToString());
        if (acceptLanguage is not null)
        {
            request.Headers.AcceptLanguage.ParseAdd(acceptLanguage);
        }

        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
