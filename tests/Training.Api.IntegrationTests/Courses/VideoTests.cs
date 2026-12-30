using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Training.Api.IntegrationTests.Courses;

/// <summary>Lesson videos belong to the company: any of its admins use them, members watch them, and they count against the plan's storage.</summary>
public sealed class VideoTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_uploaded_video_is_converted_used_in_a_lesson_and_watched_by_a_member()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var dan = await alice.JoinAsync(api, company, OrganizationRoles.Admin);
        var bob = await alice.JoinAsync(api, company);

        var uploaded = await UploadAsync(alice.Client, company, await TestClips.VideoAsync(), "lifting.mp4");
        Assert.Equal(HttpStatusCode.Accepted, uploaded.StatusCode);
        var video = await uploaded.ReadAsync<VideoResponse>();
        await ReadyAsync(dan.Client, company, video.MediaId);
        var course = await dan.Client.PublishedCourseAsync(company, "Lifting", CourseClient.Video(video.MediaId));

        var taken = await (await bob.Client.GetInAsync(company, $"/v1/courses/{course.Id}")).ReadAsync<LearnerCourse>();
        var links = taken.Lessons[0].Video!;
        var playlist = await bob.Client.GetAsync(links.Hls!.ToString(), Token);
        var halfway = await (await bob.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/watch", new { percent = 50 })).ReadAsync<LessonProgressResponse>();
        var nearlyAll = await (await bob.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/watch", new { percent = 92 })).ReadAsync<LessonProgressResponse>();
        var rewound = await (await bob.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/watch", new { percent = 10 })).ReadAsync<LessonProgressResponse>();

        Assert.Equal(HttpStatusCode.OK, playlist.StatusCode);
        Assert.StartsWith("#EXTM3U", await playlist.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        Assert.NotNull(links.Mp4);
        Assert.Equal((false, 50), (halfway.Done, halfway.WatchedPercent));
        Assert.Equal((true, CourseState.Completed), (nearlyAll.Done, nearlyAll.Course.State));
        Assert.Equal((true, 92), (rewound.Done, rewound.WatchedPercent));
        alice.Client.Dispose();
        dan.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Members_cannot_upload_and_other_companies_cannot_see_or_use_a_video()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var other = await alice.Client.CreateCompanyAsync();
        var bob = await alice.JoinAsync(api, company);
        var video = await (await UploadAsync(alice.Client, company, await TestClips.VideoAsync(), "clip.mp4")).ReadAsync<VideoResponse>();

        var byMember = await UploadAsync(bob.Client, company, await TestClips.VideoAsync(), "clip.mp4");
        var seenFromOther = await alice.Client.GetInAsync(other, $"/v1/courses/videos/{video.MediaId}");
        var usedFromOther = await alice.Client.PostCourseAsync(other, CourseClient.Course(lessons: CourseClient.Video(video.MediaId)));

        Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, seenFromOther.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, usedFromOther.StatusCode);
        Assert.Equal("unknown_video", (await usedFromOther.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        alice.Client.Dispose();
        bob.Client.Dispose();
    }

    [Fact]
    public async Task Only_videos_are_taken_and_only_within_the_plans_storage()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var full = await alice.Client.CreateCompanyAsync();
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);
        (await admin.Client.PutAsJsonAsync($"/v1/admin/organizations/{full}/plan", new { planId = BillingTests.TinyPlan }, Token)).EnsureSuccessStatusCode();

        var image = await UploadAsync(alice.Client, company, TestFiles.Png(), "photo.png");
        var overLimit = await UploadAsync(alice.Client, full, await TestClips.VideoAsync(), "clip.mp4");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, image.StatusCode);
        Assert.Equal("not_a_video", (await image.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.PaymentRequired, overLimit.StatusCode);
        Assert.Equal("storage_limit", (await overLimit.ReadAsync<JsonElement>()).GetProperty("code").GetString());
        alice.Client.Dispose();
        admin.Client.Dispose();
    }

    [Fact]
    public async Task A_lesson_with_a_video_still_converting_cannot_be_published()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var video = await (await UploadAsync(alice.Client, company, TestClips.Corrupt(), "broken.mp4")).ReadAsync<VideoResponse>();
        var course = await alice.Client.CreateCourseAsync(company, lessons: CourseClient.Video(video.MediaId));
        await Eventually.HoldsAsync(
            async () => (await (await alice.Client.GetInAsync(company, $"/v1/courses/videos/{video.MediaId}")).ReadAsync<VideoResponse>()).Status,
            status => status == "failed");

        var published = await alice.Client.SendInAsync(company, HttpMethod.Post, $"/v1/courses/{course.Id}/publish");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, published.StatusCode);
        alice.Client.Dispose();
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid company, byte[] content, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/courses/videos") { Content = form };
        request.Headers.Add(TenantResolution.HeaderName, company.ToString());
        return await client.SendAsync(request, Token);
    }

    private static Task<VideoResponse> ReadyAsync(HttpClient client, Guid company, Guid mediaId) =>
        Eventually.HoldsAsync(
            async () => await (await client.GetInAsync(company, $"/v1/courses/videos/{mediaId}")).ReadAsync<VideoResponse>(),
            video => video.Status == "ready");
}
