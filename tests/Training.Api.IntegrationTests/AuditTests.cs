using System.Net;
using System.Net.Http.Json;

namespace Training.Api.IntegrationTests;

/// <summary>
/// Audited entities keep their history. Courses are documents in the company's own database, which
/// Ekin's audit (an EF Core interceptor) does not see; the organization itself is audited.
/// </summary>
public sealed class AuditTests(ApiFactory api) : IAsyncLifetime
{
    private TestUser _user = null!;

    public async ValueTask InitializeAsync() => _user = await TestUsers.SignInNewUserAsync(api);

    public ValueTask DisposeAsync()
    {
        _user.Client.Dispose();
        return ValueTask.CompletedTask;
    }

    private HttpClient Client => _user.Client;

    [Fact]
    public async Task A_rename_is_recorded_with_the_values_before_and_after_and_only_once()
    {
        var organization = await Client.CreateOrganizationAsync("Before");
        (await Client.PutAsJsonAsync($"/v1/organizations/{organization.Id}", new { name = "After" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        // Saving the same values again changes nothing, so it is not recorded.
        (await Client.PutAsJsonAsync($"/v1/organizations/{organization.Id}", new { name = "After" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var history = await Client.GetFromJsonAsync<PagedResult<AdminAuditEntryResponse>>($"/v1/organizations/{organization.Id}/audit?pageSize=100", TestContext.Current.CancellationToken);

        var updates = history!.Items.Where(entry => entry.EntityType == "Organization" && entry.Action == "Updated").ToList();
        var renamed = Assert.Single(updates).Changes.GetProperty("Name");
        Assert.Equal(("Before", "After"), (renamed.GetProperty("from").GetString(), renamed.GetProperty("to").GetString()));
        Assert.All(history.Items, entry => Assert.NotNull(entry.ActorId));
    }

    [Fact]
    public async Task Auditors_read_the_whole_history_and_other_users_cannot()
    {
        var organization = await Client.CreateOrganizationAsync();
        var auditor = await TestUsers.SignInNewUserAsync(api, Roles.Auditor);

        var entries = await auditor.Client.GetFromJsonAsync<PagedResult<AdminAuditEntryResponse>>(
            $"/v1/admin/audit?entityType=Organization&entityId={organization.Id}",
            TestContext.Current.CancellationToken);
        var forbidden = await Client.GetAsync("/v1/admin/audit", TestContext.Current.CancellationToken);

        Assert.Equal(["Created"], entries!.Items.Select(entry => entry.Action));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        auditor.Client.Dispose();
    }
}
