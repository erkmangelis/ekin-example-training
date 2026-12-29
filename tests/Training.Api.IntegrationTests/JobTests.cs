using System.Net;

namespace Training.Api.IntegrationTests;

/// <summary>Slow work a request asks for runs as a Hangfire job: here, the emails a required course sends.</summary>
public sealed class JobTests(ApiFactory api)
{
    [Fact]
    public async Task Making_a_course_required_emails_every_member_in_the_background()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var course = await alice.Client.PublishedCourseAsync(company, $"Fire drill {Guid.NewGuid():N}");

        var required = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true, dueDays = 14 });

        Assert.Equal(HttpStatusCode.OK, required.StatusCode);
        var subject = $"Required course: {course.Title}";
        await Eventually.HoldsAsync(() => Task.FromResult(api.Emails.Received(bob.Email, subject) && api.Emails.Received(alice.Email, subject)), received => received);
        Assert.Contains("/learn/" + course.Id, api.Emails.LastMessageTo(bob.Email).TextBody, StringComparison.Ordinal);
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task A_requirement_that_is_not_valid_queues_nothing()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company);

        var refused = await alice.Client.SendInAsync(company, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.False(api.Emails.Received(alice.Email, $"Required course: {course.Title}"));
        alice.Client.Dispose();
    }
}
