using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests.Courses;

/// <summary>The sample companies, which the demo and the development seed make, through the app's own code paths.</summary>
public sealed class SampleDataTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sample_company_has_its_people_courses_progress_and_videos()
    {
        var samples = api.Services.GetRequiredService<SampleData>();
        var run = Guid.NewGuid().ToString("N")[..8];
        var company = SampleContent.Larkspur;
        var people = await samples.EnsurePeopleAsync(company, person => $"{person.Key}.{run}@sample.example", TestUsers.Password, Token);

        var id = await samples.CreateCompanyAsync(company, people, Token);

        using var maya = await SignInAsync($"maya.{run}@sample.example");
        using var priya = await SignInAsync($"priya.{run}@sample.example");
        var forOwner = await (await maya.GetInAsync(id, "/v1/courses")).ReadAsync<CourseCard[]>();
        var forMember = await (await priya.GetInAsync(id, "/v1/courses")).ReadAsync<CourseCard[]>();
        Assert.Equal(company.Courses.Length, forOwner.Length);
        Assert.Equal(company.Courses.Count(course => course.Published), forMember.Length);
        Assert.Contains(forMember, course => course.Required && course.DueAt is not null);

        await using var scope = api.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.ForOrganization(id).GetRequiredService<AppDbContext>().LessonProgress.CountAsync(Token) > 10);
        var media = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        await Eventually.HoldsAsync(
            () => media.Assets.AsNoTracking().Where(asset => asset.OrganizationId == id).Select(asset => asset.Status).ToListAsync(Token),
            statuses => statuses.Count == 2 && statuses.All(status => status == MediaStatus.Ready));
        var safety = forMember.Single(course => course.Title == "Warehouse safety essentials");
        var taken = await (await priya.GetInAsync(id, $"/v1/courses/{safety.Id}")).ReadAsync<LearnerCourse>();
        Assert.NotNull(taken.Lessons[0].Video);
        Assert.Equal(CourseState.InProgress, taken.Progress.State);
    }

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = api.CreateClient();
        var token = await TestUsers.LoginAsync(client, email, TestUsers.Password, Token);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }
}
