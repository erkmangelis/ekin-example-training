using System.ComponentModel.DataAnnotations;
using JasperFx;
using Marten;
using Microsoft.Extensions.Options;
using Npgsql;
using Weasel.Core;

namespace Training.Api.Features.Courses;

internal sealed class TrainingOptions
{
    public const string SectionName = "Training";

    /// <summary>The web app's address, for links in emails. Leave out to send emails without links.</summary>
    public Uri? AppUrl { get; set; }

    /// <summary>The largest video an admin may upload.</summary>
    [Range(1_048_576, 10L * 1024 * 1024 * 1024)]
    public long MaxVideoBytes { get; set; } = 200 * 1024 * 1024;
}

internal static class CourseSetup
{
    /// <summary>The PostgreSQL schema Marten's tables live in, in each company's database.</summary>
    public const string DocumentSchema = "documents";

    public static WebApplicationBuilder AddCourses(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<TrainingOptions>().BindConfiguration(TrainingOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();

        // Ekin's document store keeps every organization's documents in one table of the main database
        // (conjoined tenancy), even with a database per organization. A company's courses must live in
        // its own database, so here Marten has a database per tenant on one server, and the tenant id
        // is the company database's name (see docs/findings.md).
        services.AddMarten(provider =>
        {
            var options = new StoreOptions();
            options.MultiTenantedWithSingleServer(ServerConnectionString(provider));
            options.DatabaseSchemaName = DocumentSchema;
            options.UseSystemTextJsonForSerialization(EnumStorage.AsString);
            // Marten creates and extends its tables the first time it meets a company's database; it
            // never drops a column or a table.
            options.AutoCreateSchemaObjects = AutoCreate.CreateOrUpdate;
            options.Schema.For<Course>()
                .UseOptimisticConcurrency(true)
                .Metadata(metadata => metadata.Version.MapTo(course => course.Version))
                .Index(course => course.Status);
            return options;
        });

        services.AddScoped<ICompanyDocuments, CompanyDocuments>();
        services.AddScoped<ICourseStore, MartenCourseStore>();
        services.AddScoped<IProgressDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IProgressStore, EfProgressStore>();
        services.AddScoped<ICourseLimits, CourseLimits>();
        // The billing page's counts of the meters that are not monthly (Ekin counts members itself).
        services.AddScoped<ICountedMeter, CourseCount>();
        services.AddScoped<ICountedMeter, VideoStorage>();
        services.AddScoped<ICourseVideos, CourseVideos>();
        services.AddScoped<ICourseEvents, CourseEvents>();
        services.AddScoped<CourseService>();
        services.AddScoped<CompanyVideos>();
        services.AddSingleton<SampleData>();
        services.AddOptions<AssistantOptions>().BindConfiguration(AssistantOptions.SectionName).ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<CompanyPeople>();
        services.AddSingleton<CourseEmailTemplates>();
        services.AddScoped<RequiredCourseEmailJob>();
        services.AddScoped<IOrganizationData, CourseData>();
        services.AddScoped<IAccountData, ProgressAccountData>();
        return builder;
    }

    /// <summary>The server that holds companies' databases, as Ekin's <see cref="TenantDatabases"/> picks it.</summary>
    private static string ServerConnectionString(IServiceProvider provider)
    {
        var configuration = provider.GetRequiredService<IConfiguration>();
        var main = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString!;
        var server = configuration.GetConnectionString(TenantDatabases.ConnectionStringName) is { Length: > 0 } tenants ? tenants : main;
        // Marten connects to the server's maintenance database to find tenants' databases.
        return new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString;
    }
}
