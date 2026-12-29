using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Training.Api.IntegrationTests;

public sealed class RecordMetadataTests(ApiFactory api)
{
    [Fact]
    public async Task Saves_record_who_created_and_who_last_changed_an_organization()
    {
        var user = await TestUsers.SignInNewUserAsync(api);
        var me = (await user.Client.GetFromJsonAsync<MeResponse>("/v1/me", TestContext.Current.CancellationToken))!;
        var organization = await user.Client.CreateOrganizationAsync();
        (await user.Client.PutAsJsonAsync($"/v1/organizations/{organization.Id}", new { name = "Renamed" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        await using var scope = api.Services.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Organizations
            .AsNoTracking()
            .SingleAsync(row => row.Id == organization.Id, TestContext.Current.CancellationToken);

        Assert.Equal(me.Id, stored.CreatedBy);
        Assert.Equal(me.Id, stored.UpdatedBy);
        Assert.True(stored.UpdatedAt > stored.CreatedAt);
        user.Client.Dispose();
    }
}
