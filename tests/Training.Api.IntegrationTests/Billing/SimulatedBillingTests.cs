using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Training.Api.IntegrationTests.Billing;

/// <summary>
/// Without Stripe keys the app bills through a simulated provider: the same checkout, a page that
/// asks for no card, and the subscription applied the way Stripe's would be.
/// </summary>
public sealed class SimulatedBillingTests(ApiFactory api)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_owner_pays_on_the_simulated_page_and_the_company_moves_to_the_plan()
    {
        await using var app = Simulated();
        var alice = await TestUsers.SignInNewUserAsync(api);
        using var client = ClientOf(app, alice);
        var company = await alice.Client.CreateCompanyAsync();

        var checkout = await (await client.PostAsJsonAsync($"/v1/organizations/{company}/billing/checkout", new { planId = "team" }, Token)).ReadAsync<CheckoutResponse>();
        var session = System.Web.HttpUtility.ParseQueryString(new Uri(new Uri("http://app"), checkout.Url).Query)["session"]!;
        var paid = await client.PostAsync($"/v1/billing/simulated/{session}/pay", null, Token);
        var again = await client.PostAsync($"/v1/billing/simulated/{session}/pay", null, Token);
        var billing = await client.GetFromJsonAsync<BillingResponse>($"/v1/organizations/{company}/billing", Token);

        Assert.StartsWith("/simulated-checkout?session=sim_cs_", checkout.Url, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal(("team", "active", "simulated"), (billing!.Plan.Id, billing.Status, billing.Provider));
        alice.Client.Dispose();
    }

    [Fact]
    public async Task Only_the_person_who_started_the_checkout_can_pay_it()
    {
        await using var app = Simulated();
        var alice = await TestUsers.SignInNewUserAsync(api);
        var mallory = await TestUsers.SignInNewUserAsync(api);
        using var aliceClient = ClientOf(app, alice);
        using var malloryClient = ClientOf(app, mallory);
        var company = await alice.Client.CreateCompanyAsync();
        var checkout = await (await aliceClient.PostAsJsonAsync($"/v1/organizations/{company}/billing/checkout", new { planId = "team" }, Token)).ReadAsync<CheckoutResponse>();
        var session = System.Web.HttpUtility.ParseQueryString(new Uri(new Uri("http://app"), checkout.Url).Query)["session"]!;

        var byMallory = await malloryClient.PostAsync($"/v1/billing/simulated/{session}/pay", null, Token);
        var unknown = await aliceClient.PostAsync($"/v1/billing/simulated/sim_cs_{Guid.NewGuid():N}/pay", null, Token);

        Assert.Equal(HttpStatusCode.NotFound, byMallory.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        alice.Client.Dispose();
        mallory.Client.Dispose();
    }

    [Fact]
    public async Task With_stripe_keys_the_simulated_page_pays_nothing()
    {
        var alice = await TestUsers.SignInNewUserAsync(api);

        var response = await alice.Client.PostAsync($"/v1/billing/simulated/sim_cs_{Guid.NewGuid():N}/pay", null, Token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        alice.Client.Dispose();
    }

    [Fact]
    public async Task The_plans_show_their_monthly_price()
    {
        await using var app = Simulated();
        using var anonymous = app.CreateClient();

        var plans = await anonymous.GetFromJsonAsync<PlanResponse[]>("/v1/billing/plans", Token);

        var team = Assert.Single(plans!, plan => plan.Id == "team");
        Assert.Equal((49m, "USD", true), (team.MonthlyPrice, team.Currency, team.Purchasable));
    }

    private WebApplicationFactory<Program> Simulated() =>
        api.WithWebHostBuilder(builder => builder.UseSetting("Billing:Stripe:SecretKey", ""));

    private static HttpClient ClientOf(WebApplicationFactory<Program> app, TestUser user)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", user.AccessToken);
        return client;
    }
}
