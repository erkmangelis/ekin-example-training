using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests;

public sealed class JobIdempotencyTests(ApiFactory api)
{
    [Fact]
    public async Task Running_the_email_job_again_sends_nothing_twice()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, $"Once {Guid.NewGuid():N}");
        var subject = $"Required course: {course.Title}";
        (await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true, dueDays = 7 })).EnsureSuccessStatusCode();
        await Eventually.HoldsAsync(() => Task.FromResult(api.Emails.Count(alice.Email, subject)), count => count == 1);
        await using var scope = api.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.ForOrganization(company).GetRequiredService<ICourseStore>().FindAsync(course.Id, TestContext.Current.CancellationToken);

        // Second and third deliveries of the same job, as after a crash or a retry.
        await RunAsync(new RequiredCourseEmail(company, course.Id, stored!.RequiredSince!.Value));
        await RunAsync(new RequiredCourseEmail(company, course.Id, stored.RequiredSince.Value));

        Assert.Equal(1, api.Emails.Count(alice.Email, subject));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_run_that_throws_leaves_the_key_free_so_a_retry_runs_the_work()
    {
        var key = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunOnceAsync(key, _ => throw new InvalidOperationException("Broken on purpose.")));
        var retried = await RunOnceAsync(key, _ => Task.CompletedTask);
        var repeated = await RunOnceAsync(key, _ => Task.CompletedTask);

        Assert.True(retried);
        Assert.False(repeated);
    }

    private async Task RunAsync(RequiredCourseEmail args)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RequiredCourseEmailJob>().RunAsync(args, TestContext.Current.CancellationToken);
    }

    private async Task<bool> RunOnceAsync(string key, Func<CancellationToken, Task> work)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<JobIdempotency>().RunOnceAsync("test", key, work, TestContext.Current.CancellationToken);
    }
}
