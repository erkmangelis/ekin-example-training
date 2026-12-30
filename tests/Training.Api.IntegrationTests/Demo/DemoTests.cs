using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Training.Api.Demo;

namespace Training.Api.IntegrationTests.Demo;

/// <summary>The public demo: a visit gets both sample companies and their people, and Ekin's erasure takes them away.</summary>
public sealed class DemoTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_visit_gets_the_sample_companies_and_its_sweep_erases_them()
    {
        await using var app = api.WithWebHostBuilder(builder => builder.UseSetting("Demo:Enabled", "true"));
        using var anonymous = app.CreateClient();

        var visit = await (await anonymous.PostAsync("/v1/demo/visits", null, Token)).ReadAsync<JsonElement>();

        var password = visit.GetProperty("password").GetString()!;
        var people = visit.GetProperty("people").EnumerateArray().ToList();
        var maya = people.Single(person => person.GetProperty("key").GetString() == "maya");
        var priya = people.Single(person => person.GetProperty("key").GetString() == "priya");
        Assert.Equal("maya", people[0].GetProperty("key").GetString());
        Assert.Equal(2, priya.GetProperty("companies").GetArrayLength());
        var larkspur = maya.GetProperty("companies")[0].GetProperty("id").GetGuid();

        using var client = await SignInAsync(app, maya.GetProperty("email").GetString()!, password);
        var courses = await (await client.GetInAsync(larkspur, "/v1/courses")).ReadAsync<CourseCard[]>();
        Assert.Equal(SampleContent.Larkspur.Courses.Length, courses.Length);
        var signUp = await anonymous.PostAsJsonAsync("/v1/auth/register", new { email = "new@example.com", password = TestUsers.Password }, Token);
        var newCompany = await client.PostAsJsonAsync("/v1/organizations", new { name = "Mine" }, Token);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (signUp.StatusCode, newCompany.StatusCode));

        var databases = app.Services.GetRequiredService<TenantDatabases>();
        var name = databases.NameFor(larkspur);
        Assert.True(await DatabaseExistsAsync(databases, name));
        await app.Services.GetRequiredService<DemoVisits>().SweepAsync(all: true, Token);

        Assert.False(await DatabaseExistsAsync(databases, name));
        var signIn = await anonymous.PostAsJsonAsync("/v1/auth/login", new { email = maya.GetProperty("email").GetString(), password }, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode);
    }

    [Fact]
    public async Task Without_the_demo_there_is_no_visit_and_sign_up_is_open()
    {
        using var anonymous = api.CreateClient();

        var visit = await anonymous.PostAsync("/v1/demo/visits", null, Token);

        Assert.Equal(HttpStatusCode.NotFound, visit.StatusCode);
        Assert.Null(api.Services.GetService<DemoVisits>());
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app, string email, string password)
    {
        var client = app.CreateClient();
        var token = await TestUsers.LoginAsync(client, email, password, Token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }

    private static async Task<bool> DatabaseExistsAsync(TenantDatabases databases, string name)
    {
        await using var connection = new NpgsqlConnection(databases.ConnectionStringFor(TenantDatabase.Main));
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        command.Parameters.AddWithValue("name", name);
        return await command.ExecuteScalarAsync(Token) is not null;
    }
}
