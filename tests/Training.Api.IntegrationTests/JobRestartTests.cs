using Hangfire;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests;

public sealed class JobRestartTests(ApiFactory api)
{
    [Fact]
    public async Task A_queued_job_survives_a_restart_and_runs_afterwards()
    {
        // A queue of its own, so the shared test app's server leaves this job alone.
        var queue = $"restart_{Guid.NewGuid():N}";
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, $"Restart {Guid.NewGuid():N}");
        // Required straight in the store, so no job is queued here: the one below is the only one.
        var args = await RequireQuietlyAsync(company, course.Id);

        // An app that queues jobs without running them, then stops.
        string jobId;
        await using (var before = Restarted(queue, runServer: false))
        {
            jobId = await before.Services.GetRequiredService<IJobQueue>()
                .EnqueueAsync<RequiredCourseEmailJob, RequiredCourseEmail>(args, TestContext.Current.CancellationToken);
        }

        // The app starts again, this time with a server for that queue.
        await using var after = Restarted(queue, runServer: true);
        var monitoring = after.Services.GetRequiredService<JobStorage>().GetMonitoringApi();
        await Eventually.HoldsAsync(() => Task.FromResult(monitoring.JobDetails(jobId).History[0].StateName), state => state == "Succeeded");
        Assert.True(api.Emails.Received(alice.Email, $"Required course: {course.Title}"));
        alice.Client.Dispose();
    }

    private async Task<RequiredCourseEmail> RequireQuietlyAsync(Guid company, Guid courseId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.ForOrganization(company).GetRequiredService<ICourseStore>();
        var stored = (await store.FindAsync(courseId, TestContext.Current.CancellationToken))!;
        var version = stored.Version;
        (stored.Required, stored.DueDays, stored.RequiredSince) = (true, 7, DateTimeOffset.UtcNow);
        Assert.Equal(CourseSaveResult.Saved, await store.TryUpdateAsync(stored, version, TestContext.Current.CancellationToken));
        return new RequiredCourseEmail(company, courseId, stored.RequiredSince.Value);
    }

    private WebApplicationFactory<Program> Restarted(string queue, bool runServer) =>
        api.WithWebHostBuilder(builder => builder
            .UseSetting("Jobs:Queue", queue)
            .UseSetting("Jobs:RunServer", runServer ? "true" : "false"));
}
