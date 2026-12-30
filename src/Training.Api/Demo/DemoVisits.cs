using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Training.Api.Demo;

/// <summary>One sample person of a visit: who they are, where, and the email to sign in with.</summary>
internal sealed record DemoPerson(string Key, string Name, string Email, IReadOnlyList<DemoMembership> Companies);

internal sealed record DemoMembership(Guid Id, string Name, string Role);

/// <param name="Id">The visit; its account emails carry it.</param>
/// <param name="ExpiresAt">When the visit's companies and accounts are erased.</param>
/// <param name="Password">The password of every account of this visit, made for it alone.</param>
/// <param name="People">The sample people, owners first.</param>
internal sealed record DemoVisit(Guid Id, DateTimeOffset ExpiresAt, string Password, IReadOnlyList<DemoPerson> People);

/// <summary>
/// Every visitor gets both sample companies, each with a database of its own like any company made in
/// the app, and accounts whose emails exist only in this visit. Nobody sees another visitor's companies
/// (the app's own tenancy sees to that), and coming back starts from the sample data again. When the visit
/// runs out, Ekin's own erasure (<see cref="DataDeletion"/>) removes it: the companies' databases, media,
/// lesson index, usage records and accounts.
/// </summary>
internal sealed partial class DemoVisits(
    IServiceScopeFactory scopes,
    SampleData samples,
    TenantDatabases databases,
    IOptions<DemoOptions> options,
    TimeProvider time,
    ILogger<DemoVisits> logger) : IDisposable
{
    /// <summary>Every demo email ends with this, so the demo finds its own accounts and nothing else.</summary>
    public const string EmailDomain = "demo.invalid";

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _visits = new();
    private readonly SemaphoreSlim _starting = new(2, 2);
    private readonly SemaphoreSlim _template = new(1, 1);
    private bool _templateReady;

    public int Alive => _visits.Count;

    public async Task<DemoVisit?> StartAsync(CancellationToken cancellationToken)
    {
        if (_visits.Count >= options.Value.MaxVisits)
        {
            return null;
        }

        await _starting.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            var id = Guid.CreateVersion7(now);
            var expires = now.AddMinutes(options.Value.VisitMinutes);
            _visits[id] = expires;
            var password = $"Demo-{Convert.ToHexString(RandomNumberGenerator.GetBytes(9))}";
            string Email(SamplePerson person) => $"{person.Key}.{id:N}@{EmailDomain}";

            try
            {
                return await CreateAsync(id, expires, password, Email, cancellationToken);
            }
            catch
            {
                // Whatever was made goes with the next sweep.
                _visits[id] = now;
                throw;
            }
        }
        finally
        {
            _starting.Release();
        }
    }

    private async Task<DemoVisit> CreateAsync(Guid id, DateTimeOffset expires, string password, Func<SamplePerson, string> email, CancellationToken cancellationToken)
    {
        var memberships = new Dictionary<string, List<DemoMembership>>(StringComparer.Ordinal);
        var names = new Dictionary<string, (string Name, string Email)>(StringComparer.Ordinal);
        foreach (var company in SampleContent.Companies)
        {
            var people = await samples.EnsurePeopleAsync(company, email, password, cancellationToken);
            var companyId = await samples.CreateCompanyAsync(company, people, cancellationToken, CopyTemplateAsync);
            foreach (var person in company.People)
            {
                names.TryAdd(person.Key, (person.Name, email(person)));
                (memberships.TryGetValue(person.Key, out var list) ? list : memberships[person.Key] = []).Add(new(companyId, company.Name, person.Role));
            }
        }

        LogStarted(logger, id, _visits.Count);
        var everyone = memberships
            .OrderBy(entry => entry.Value.Min(membership => Rank(membership.Role)))
            .Select(entry => new DemoPerson(entry.Key, names[entry.Key].Name, names[entry.Key].Email, entry.Value))
            .ToList();
        return new DemoVisit(id, expires, password, everyone);
    }

    /// <summary>Erases the visits that ran out, or on startup every demo account and its companies.</summary>
    public async Task SweepAsync(bool all, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var ended = all ? null : _visits.Where(visit => visit.Value <= now).Select(visit => visit.Key).ToList();
        if (ended is { Count: 0 })
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var suffixes = ended?.Select(visit => $".{visit:N}@{EmailDomain}".ToUpperInvariant()).ToList();
        var accounts = await users.Users.AsNoTracking()
            .Where(user => user.NormalizedEmail != null && user.NormalizedEmail.EndsWith("@" + EmailDomain.ToUpperInvariant()))
            .Select(user => new { user.Id, user.NormalizedEmail })
            .ToListAsync(cancellationToken);
        var gone = accounts.Where(account => suffixes is null || suffixes.Any(suffix => account.NormalizedEmail!.EndsWith(suffix, StringComparison.Ordinal))).Select(account => account.Id).ToList();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deletion = scope.ServiceProvider.GetRequiredService<DataDeletion>();
        var companies = await db.Memberships.AsNoTracking()
            .Where(membership => gone.Contains(membership.UserId))
            .Select(membership => membership.OrganizationId)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var company in companies)
        {
            await deletion.EraseOrganizationAsync(company, cancellationToken);
        }

        foreach (var account in gone)
        {
            await deletion.EraseAccountAsync(account, cancellationToken);
        }

        foreach (var visit in ended ?? [.. _visits.Keys])
        {
            _visits.TryRemove(visit, out _);
        }

        if (gone.Count > 0)
        {
            LogErased(logger, companies.Count, gone.Count, _visits.Count);
        }
    }

    /// <summary>
    /// A company database for the demo is a copy of a migrated template, which takes a fraction of the
    /// time of migrating each one. The template is made once per run of the app, from the same migrations.
    /// </summary>
    private async Task CopyTemplateAsync(string databaseName, CancellationToken cancellationToken)
    {
        var template = new TenantDatabase(databases.NameFor(Guid.Empty));
        await _template.WaitAsync(cancellationToken);
        try
        {
            if (!_templateReady)
            {
                await databases.MigrateAsync(template, cancellationToken);
                _templateReady = true;
            }

            await using (var templateConnection = new NpgsqlConnection(databases.ConnectionStringFor(template)))
            {
                // Copying needs the template to have no open connections, pooled ones included.
                NpgsqlConnection.ClearPool(templateConnection);
            }

            await using var connection = new NpgsqlConnection(databases.ConnectionStringFor(TenantDatabase.Main));
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            // Both names come from TenantDatabases (a prefix and a Guid), never from a client.
            command.CommandText = $"CREATE DATABASE \"{databaseName}\" TEMPLATE \"{template.Name}\"";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            _template.Release();
        }
    }

    public void Dispose()
    {
        _starting.Dispose();
        _template.Dispose();
    }

    private static int Rank(string role) => role switch
    {
        OrganizationRoles.Owner => 0,
        OrganizationRoles.Admin => 1,
        _ => 2,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Demo visit {VisitId} started; {Count} visits alive")]
    private static partial void LogStarted(ILogger logger, Guid visitId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Erased {Companies} demo companies and {Accounts} demo accounts; {Count} visits alive")]
    private static partial void LogErased(ILogger logger, int companies, int accounts, int count);
}
