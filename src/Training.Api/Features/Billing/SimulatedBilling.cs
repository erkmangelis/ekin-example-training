using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Training.Api.Features.Billing;

/// <summary>Where the simulated checkout page lives, and whether the simulation may stand in for Stripe.</summary>
internal sealed class SimulatedBillingOptions
{
    public const string SectionName = "Billing:Simulated";

    /// <summary>Use the simulation when Stripe has no keys. Never on in Production unless a demo asks for it.</summary>
    public bool Enabled { get; set; }

    /// <summary>The web app's checkout page; the session id is added as <c>?session=</c>.</summary>
    public string CheckoutUrl { get; set; } = "/simulated-checkout";
}

/// <summary>
/// A payment provider that charges nothing, for development and the demo, when Stripe has no keys.
/// It takes the steps Stripe takes, through the same <see cref="SubscriptionSync"/>: a checkout
/// session, a hosted page (the web app's, which asks for no card), a confirmation, then the
/// subscription the app reads back.
/// </summary>
internal sealed class SimulatedBilling(IServiceScopeFactory scopes, IOptions<BillingOptions> billing, IOptions<SimulatedBillingOptions> options) : IBillingProvider
{
    public const string ProviderName = "simulated";

    // Cancelled subscriptions: the simulated provider's own record, as Stripe keeps its own.
    private static readonly ConcurrentDictionary<string, bool> _cancelled = new(StringComparer.Ordinal);

    public string Name => ProviderName;

    public bool IsConfigured => true;

    public Task<CheckoutStarted> StartCheckoutAsync(CheckoutStart checkout, CancellationToken cancellationToken)
    {
        var session = $"sim_cs_{Guid.NewGuid():N}";
        var url = $"{options.Value.CheckoutUrl}?session={session}&plan={Uri.EscapeDataString(checkout.Plan.Id)}";
        return Task.FromResult(new CheckoutStarted(session, new CheckoutResponse(url)));
    }

    public Task CancelAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        _cancelled[subscription.ProviderSubscriptionId!] = true;
        return Task.CompletedTask;
    }

    /// <summary>The simulation has no webhooks: <see cref="PayAsync"/> confirms the payment directly.</summary>
    public BillingNotification? ReadWebhook(IHeaderDictionary headers, byte[] body) => null;

    public async Task<ProviderSubscription?> FindSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<BillingDbContext>().Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Provider == ProviderName && item.ProviderSubscriptionId == subscriptionId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        return new ProviderSubscription(
            subscriptionId,
            row.OrganizationId,
            row.CustomerId,
            billing.Value.Plans.TryGetValue(row.PlanId, out var plan) ? SimulatedPrice(row.PlanId, plan) : null,
            SubscriptionStatus.Active,
            row.CurrentPeriodEnd,
            _cancelled.ContainsKey(subscriptionId));
    }

    /// <summary>The price a plan is billed with here: its Stripe price, or a made-up one when it has none.</summary>
    public static string SimulatedPrice(string planId, PlanOptions plan) =>
        plan.StripePriceId is { Length: > 0 } price ? price : $"sim_price_{planId}";

    /// <summary>The "payment" on the simulated checkout page: the checkout's owner pays, and the subscription starts.</summary>
    public static async Task<Results<Ok, NotFound, ProblemHttpResult>> PayAsync(
        string session,
        ClaimsPrincipal user,
        BillingDbContext db,
        IBillingProvider provider,
        SubscriptionSync sync,
        IOptions<BillingOptions> options,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (provider is not SimulatedBilling)
        {
            return TypedResults.NotFound();
        }

        var checkout = await db.Checkouts.FirstOrDefaultAsync(item => item.Provider == ProviderName && item.Id == session, cancellationToken);
        if (checkout is null || checkout.StartedBy != user.GetUserId())
        {
            return TypedResults.NotFound();
        }

        if (!options.Value.Plans.TryGetValue(checkout.PlanId, out var plan))
        {
            return TypedResults.NotFound();
        }

        var now = time.GetUtcNow();
        var reported = new ProviderSubscription(
            $"sim_sub_{checkout.OrganizationId:N}_{now.ToUnixTimeMilliseconds()}",
            checkout.OrganizationId,
            $"sim_cus_{checkout.OrganizationId:N}",
            SimulatedPrice(checkout.PlanId, plan),
            SubscriptionStatus.Active,
            now.AddMonths(1),
            CancelAtPeriodEnd: false);
        await sync.ApplyAsync(reported, checkout.OrganizationId, cancellationToken);
        db.Checkouts.Remove(checkout);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok();
    }
}
