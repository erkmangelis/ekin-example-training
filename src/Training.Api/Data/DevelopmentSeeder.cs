using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Training.Api.Data;

/// <summary>Sample data for local development. Never runs outside the Development environment.</summary>
internal sealed partial class DevelopmentSeeder(
    AppDbContext db,
    UserManager<AppUser> users,
    SampleData samples,
    IConfiguration configuration,
    ILogger<DevelopmentSeeder> logger)
{
    public const string UserEmail = "dev@example.com";

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        // The password comes from user secrets: dotnet user-secrets set DevelopmentSeed:UserPassword "<password>"
        var password = configuration["DevelopmentSeed:UserPassword"];
        if (string.IsNullOrEmpty(password))
        {
            LogSeedSkipped(logger);
            return;
        }

        var user = await users.FindByEmailAsync(UserEmail);
        if (user is null)
        {
            user = new AppUser { UserName = UserEmail, Email = UserEmail, EmailConfirmed = true };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create the development user: {string.Join("; ", created.Errors.Select(error => error.Description))}");
            }

            await users.AddToRoleAsync(user, Roles.Admin);
        }

        // A sample company with courses, the same one the demo gives each visitor.
        var ownsCompany = await db.Memberships.Where(membership => membership.UserId == user.Id && membership.Role == OrganizationRoles.Owner)
            .Join(db.Organizations.Where(organization => organization.DatabaseName != null), membership => membership.OrganizationId, organization => organization.Id, (_, organization) => organization.Id)
            .AnyAsync(cancellationToken);
        if (!ownsCompany)
        {
            // The other people get accounts without a password: they fill the report but cannot sign in.
            var company = SampleContent.Larkspur;
            var people = await samples.EnsurePeopleAsync(company, person => $"{person.Key}@larkspur.example", password: null, cancellationToken);
            people[company.People.First(person => person.Role == OrganizationRoles.Owner).Key] = user.Id;
            await samples.CreateCompanyAsync(company, people, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seed skipped: set DevelopmentSeed:UserPassword in user secrets to create " + UserEmail + " with a sample company.")]
    private static partial void LogSeedSkipped(ILogger logger);
}
