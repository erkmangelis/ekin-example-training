using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests.Tenancy;

/// <summary>
/// One company's data must never reach another, through any path: the document store, queries,
/// files, or code that forgot to name an organization. The same user in two organizations is the
/// sharpest test, because owner checks alone would let it through.
/// </summary>
public sealed class TenantIsolationTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_course_in_one_company_is_invisible_from_another()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        var second = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(first, "Plans");

        var fromSecond = await alice.Client.GetInAsync(second, $"/v1/courses/{course.Id}");
        var draftFromSecond = await alice.Client.GetInAsync(second, $"/v1/courses/{course.Id}/draft");
        var listedInSecond = await (await alice.Client.GetInAsync(second, "/v1/courses")).ReadAsync<CourseCard[]>();
        var fromFirst = await alice.Client.GetInAsync(first, $"/v1/courses/{course.Id}");

        Assert.Equal(HttpStatusCode.NotFound, fromSecond.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, draftFromSecond.StatusCode);
        Assert.Empty(listedInSecond);
        Assert.Equal(HttpStatusCode.OK, fromFirst.StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_course_cannot_be_changed_or_deleted_from_another_company()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        var second = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.CreateCourseAsync(first, "Budget");

        var updated = await alice.Client.SendInAsync(second, HttpMethod.Put, $"/v1/courses/{course.Id}", CourseClient.Course("Hijacked"));
        var published = await alice.Client.SendInAsync(second, HttpMethod.Post, $"/v1/courses/{course.Id}/publish");
        var required = await alice.Client.SendInAsync(second, HttpMethod.Put, $"/v1/courses/{course.Id}/requirement", new { required = true, dueDays = 7 });
        var deleted = await alice.Client.SendInAsync(second, HttpMethod.Delete, $"/v1/courses/{course.Id}");

        Assert.All([updated, published, required, deleted], response => Assert.Equal(HttpStatusCode.NotFound, response.StatusCode));
        var kept = await (await alice.Client.GetInAsync(first, $"/v1/courses/{course.Id}/draft")).ReadAsync<CourseDraft>();
        Assert.Equal(("Budget", CourseStatus.Draft), (kept.Title, kept.Status));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Progress_in_one_company_never_counts_in_another()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        var second = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(first, "Safety");
        var lesson = course.Lessons[0].Id;

        var fromSecond = await alice.Client.PostInAsync(second, $"/v1/courses/{course.Id}/lessons/{lesson}/complete", new { });
        var inFirst = await alice.Client.PostInAsync(first, $"/v1/courses/{course.Id}/lessons/{lesson}/complete", new { });

        Assert.Equal(HttpStatusCode.NotFound, fromSecond.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inFirst.StatusCode);
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.ForOrganization(second).GetRequiredService<AppDbContext>();
        Assert.False(await db.LessonProgress.AnyAsync(Token));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Each_company_keeps_its_rows_in_its_own_database()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var first = await alice.Client.CreateCompanyAsync();
        _ = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(first);
        (await alice.Client.PostInAsync(first, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();

        await using var scope = api.Services.CreateAsyncScope();
        var databases = scope.ServiceProvider.GetRequiredService<TenantDatabases>();
        var name = (await databases.ForOrganizationAsync(first, Token)).Name;
        await using var connection = new Npgsql.NpgsqlConnection(databases.ConnectionStringFor(new TenantDatabase(name)));
        await connection.OpenAsync(Token);
        await using var command = new Npgsql.NpgsqlCommand("""SELECT count(*) FROM "LessonProgress" """, connection);

        Assert.NotNull(name);
        Assert.Equal(1L, (long)(await command.ExecuteScalarAsync(Token))!);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_file_in_one_organization_is_invisible_from_another()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var other = await alice.Client.CreateOrganizationAsync();
        // Uploaded with no organization named: it goes to the personal one.
        var file = await TestFiles.UploadOkAsync(alice.Client, TestFiles.Png(), "private.png");

        var record = await alice.Client.GetInAsync(other.Id, $"/v1/files/{file.Id}");
        var content = await alice.Client.GetInAsync(other.Id, $"/v1/files/{file.Id}/content");
        var listed = await (await alice.Client.GetInAsync(other.Id, "/v1/files")).Content.ReadFromJsonAsync<PagedResult<FileResponse>>(Token);

        Assert.Equal(HttpStatusCode.NotFound, record.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, content.StatusCode);
        Assert.DoesNotContain(listed!.Items, item => item.Id == file.Id);
        Assert.Equal(HttpStatusCode.OK, (await alice.Client.GetAsync($"/v1/files/{file.Id}", Token)).StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Work_that_names_no_organization_reads_nothing()
    {
        // A personal organization keeps its rows in the main database, beside everyone else's.
        var alice = await TestUsers.SignInNewUserAsync(api);
        var personal = await alice.Client.PersonalOrganizationIdAsync();
        await using (var writing = api.Services.CreateAsyncScope())
        {
            var inPersonal = writing.ServiceProvider.ForOrganization(personal).GetRequiredService<AppDbContext>();
            inPersonal.LessonProgress.Add(new LessonProgress { Id = Guid.CreateVersion7(), UserId = "someone", CourseId = Guid.NewGuid(), LessonId = Guid.NewGuid() });
            await inPersonal.SaveChangesAsync(Token);
        }

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Rows exist, but a scope with no organization sees none of them: forgetting fails closed.
        Assert.False(await db.LessonProgress.AnyAsync(Token));
        Assert.True(await db.LessonProgress.IgnoreQueryFilters([TenantFilter.Name]).AnyAsync(Token));
    }

    [Fact]
    public async Task A_row_of_another_organization_never_saves()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.ForOrganization(Guid.NewGuid()).GetRequiredService<AppDbContext>();
        db.LessonProgress.Add(new LessonProgress { Id = Guid.CreateVersion7(), OrganizationId = Guid.NewGuid(), UserId = "someone", CourseId = Guid.NewGuid(), LessonId = Guid.NewGuid() });

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Token));
    }

    [Fact]
    public async Task A_new_row_needs_an_organization()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.LessonProgress.Add(new LessonProgress { Id = Guid.CreateVersion7(), UserId = "someone", CourseId = Guid.NewGuid(), LessonId = Guid.NewGuid() });

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Token));
    }

    [Fact]
    public async Task Every_tenant_owned_entity_has_the_tenant_filter()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<AppDbContext>().Model;

        var owned = model.GetEntityTypes().Where(entity => typeof(ITenantOwned).IsAssignableFrom(entity.ClrType)).ToList();

        Assert.NotEmpty(owned);
        Assert.All(owned, entity => Assert.NotNull(entity.FindDeclaredQueryFilter(TenantFilter.Name)));
    }
}
