using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests.Tenancy;

/// <summary>
/// Organizations people create keep their data in a database of their own; personal organizations,
/// accounts and organizations themselves stay in the main one. Every path that reaches data must
/// find the right database: requests, jobs, cleanup and platform admins.
/// </summary>
public sealed class TenantDatabaseTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_organization_gets_a_migrated_database_of_its_own()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var organization = await alice.Client.CreateOrganizationAsync();

        await using var scope = api.Services.CreateAsyncScope();
        var database = await scope.ServiceProvider.GetRequiredService<TenantDatabases>().ForOrganizationAsync(organization.Id, Token);
        var db = scope.ServiceProvider.ForOrganization(organization.Id).GetRequiredService<AppDbContext>();

        Assert.NotNull(database.Name);
        Assert.Contains(organization.Id.ToString("N"), database.Name, StringComparison.Ordinal);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Token));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_companys_courses_and_progress_live_in_its_database_and_not_in_the_main_one()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, "Own database");
        (await alice.Client.PostInAsync(company, $"/v1/courses/{course.Id}/lessons/{course.Lessons[0].Id}/complete", new { })).EnsureSuccessStatusCode();

        await using var scope = api.Services.CreateAsyncScope();
        var databases = scope.ServiceProvider.GetRequiredService<TenantDatabases>();
        var own = new TenantDatabase((await databases.ForOrganizationAsync(company, Token)).Name);

        Assert.Equal(1L, await CountAsync(databases, own, "documents.mt_doc_course"));
        Assert.Equal(1L, await CountAsync(databases, own, "public.\"LessonProgress\""));
        // Only this course's rows: personal organizations keep progress in the main database, and other
        // tests write some there at the same time.
        Assert.Equal(0L, await CountAsync(databases, TenantDatabase.Main, $"public.\"LessonProgress\" WHERE \"CourseId\" = '{course.Id}'"));
        Assert.Null(await ScalarAsync(databases, TenantDatabase.Main, "SELECT to_regclass('documents.mt_doc_course')::text"));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task A_personal_organization_has_no_database_and_no_training()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var personal = await alice.Client.PersonalOrganizationIdAsync();

        var courses = await alice.Client.GetInAsync(personal, "/v1/courses");
        var created = await alice.Client.PostCourseAsync(personal, CourseClient.Course());

        await using var scope = api.Services.CreateAsyncScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<TenantDatabases>().ForOrganizationAsync(personal, Token)).Name);
        Assert.Equal(HttpStatusCode.Conflict, courses.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, created.StatusCode);
        Assert.Equal("company_required", (await created.ReadAsync<System.Text.Json.JsonElement>()).GetProperty("code").GetString());
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Platform_admins_see_each_database_and_its_migrations()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var organization = await alice.Client.CreateOrganizationAsync();
        var admin = await TestUsers.SignInNewUserAsync(api, Roles.Admin);

        var databases = await admin.Client.GetFromJsonAsync<TenantDatabaseStatus[]>("/v1/admin/organizations/databases", Token);
        var migrated = await admin.Client.PostAsync("/v1/admin/organizations/databases/migrate", null, Token);

        var own = Assert.Single(databases!, status => status.OrganizationId == organization.Id);
        Assert.True(own.Applied > 0);
        Assert.Empty(own.Pending);
        Assert.Null(own.Error);
        Assert.Equal(HttpStatusCode.OK, migrated.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.Client.GetAsync("/v1/admin/organizations/databases", Token)).StatusCode);
        alice.Client.Dispose();
        admin.Client.Dispose();
    }

    [Fact]
    public async Task Work_over_every_database_skips_one_dropped_while_its_organization_is_erased()
    {
        // Erasing an organization drops its database a moment before the organization row goes, so
        // work over every database can find a name that no longer has a database behind it.
        var alice = await TestUsers.SignInNewUserAsync(api);
        var organization = await alice.Client.CreateOrganizationAsync();
        await using var scope = api.Services.CreateAsyncScope();
        var databases = scope.ServiceProvider.GetRequiredService<TenantDatabases>();
        await databases.DropAsync(organization.Id, await databases.ForOrganizationAsync(organization.Id, Token), Token);

        var counts = await databases.ForEachDatabaseAsync(
            (services, cancellationToken) => services.GetRequiredService<AppDbContext>().LessonProgress.IgnoreQueryFilters([TenantFilter.Name]).CountAsync(cancellationToken),
            Token);

        Assert.NotEmpty(counts);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Organizations.Where(stored => stored.Id == organization.Id).ExecuteDeleteAsync(Token);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Two_runs_dropping_the_same_database_at_once_both_succeed()
    {
        // Two instances' cleanup loops can erase the same organization side by side; whichever drops
        // the database second must not fail because it is already gone.
        var alice = await TestUsers.SignInNewUserAsync(api);
        var organization = await alice.Client.CreateOrganizationAsync();
        await using var scope = api.Services.CreateAsyncScope();
        var databases = scope.ServiceProvider.GetRequiredService<TenantDatabases>();
        var database = await databases.ForOrganizationAsync(organization.Id, Token);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => databases.DropAsync(organization.Id, database, Token)));
        await databases.DropAsync(organization.Id, database, Token);

        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Organizations.Where(stored => stored.Id == organization.Id).ExecuteDeleteAsync(Token);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Work_that_entered_an_erased_company_does_not_bring_its_database_back()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        var course = await alice.Client.PublishedCourseAsync(company, "Erased");

        // A job enters the company, then the company is erased before it reads its course. The job runs
        // in another instance, whose Marten has not met this company yet: that is when Marten creates
        // a missing database.
        await using var other = api.WithWebHostBuilder(_ => { });
        await using var job = other.Services.CreateAsyncScope();
        job.ServiceProvider.GetRequiredService<TenantContext>().Enter(company);
        var databases = job.ServiceProvider.GetRequiredService<TenantDatabases>();
        var name = (await databases.ForOrganizationAsync(company, Token)).Name!;
        await using (var erasing = api.Services.CreateAsyncScope())
        {
            await erasing.ServiceProvider.GetRequiredService<DataDeletion>().EraseOrganizationAsync(company, Token);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.ServiceProvider.GetRequiredService<ICourseStore>().FindAsync(course.Id, Token));
        Assert.False(await databases.ExistsAsync(new TenantDatabase(name), Token));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Migrating_every_database_does_not_make_one_that_erasing_dropped()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);
        var company = await alice.Client.CreateCompanyAsync();
        await using var scope = api.Services.CreateAsyncScope();
        var databases = scope.ServiceProvider.GetRequiredService<TenantDatabases>();
        var database = await databases.ForOrganizationAsync(company, Token);

        // Erasing drops the database first and removes the organization's row after; another
        // instance starting in between migrates every organization it still sees.
        await databases.DropAsync(company, database, Token);
        await databases.MigrateAllAsync(Token);

        Assert.False(await databases.ExistsAsync(database, Token));
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Organizations.Where(stored => stored.Id == company).ExecuteDeleteAsync(Token);
        alice.Client.Dispose();
    }

    private static async Task<long> CountAsync(TenantDatabases databases, TenantDatabase database, string table) =>
        (long)(await ScalarAsync(databases, database, $"SELECT count(*) FROM {table}"))!;

    private static async Task<object?> ScalarAsync(TenantDatabases databases, TenantDatabase database, string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(databases.ConnectionStringFor(database));
        await connection.OpenAsync(Token);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Token);
        return value is DBNull ? null : value;
    }
}
