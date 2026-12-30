# Plans and billing

Every organization is on a plan. A plan names the features it includes and the limits it sets, and
the API answers **402 Payment Required** when an organization asks for something its plan does not
allow, so a client can offer an upgrade instead of an error.
Organizations pay for a plan through [Stripe](https://stripe.com) Checkout, and Stripe's signed
webhooks keep each organization's subscription in step. Without Stripe keys the app pays through a
simulated provider instead (see [Without Stripe](#without-stripe-the-simulated-provider)).

The code is in `src/Training.Api/Features/Billing`.

## Plans

Plans live in configuration, under `Billing:Plans`, not in the database: a plan is a promise in your
pricing page and your code, so it changes with a release, not with a click.

```json
"Billing": {
  "DefaultPlan": "free",
  "Plans": {
    "free": { "Name": "Free", "Features": [ "ai" ], "Limits": { "members": 10, "courses": 3, "video-mb": 500, "questions": 50 } },
    "team": { "Name": "Team", "MonthlyPrice": 49, "Currency": "USD", "Features": [ "ai" ], "StripePriceId": "price_…",
              "Limits": { "members": 100, "video-mb": 20480, "questions": 2000 } },
    "business": { "Name": "Business", "MonthlyPrice": 199, "Currency": "USD", "Features": [ "ai" ], "StripePriceId": "price_…",
                  "Limits": { "video-mb": 204800, "questions": 20000 } }
  }
}
```

- A plan id is lower case with dashes. Organizations with no subscription are on `DefaultPlan`.
- `Features` lists what a plan includes. The names are constants in `PlanFeatures`.
- `Limits` sets a number per meter. A meter a plan does not name has no limit. The meters are
  constants in `Meters`: `questions` counts assistant questions per calendar month (UTC); `members`
  counts the company's members and open invitations, `courses` its courses (drafts too) and
  `video-mb` the megabytes of its uploaded files, all three counted from the data.
- `MonthlyPrice` and `Currency` are what the pricing page shows; they are the app's own addition,
  since Ekin's plans have no price (Stripe has it).
- A feature or meter the code does not know stops the app at startup, so a typo cannot quietly
  give a plan everything.
- `StripePriceId` links a plan to a recurring price in Stripe. Only plans with one can be bought.

`GET /v1/billing/plans` lists them for a pricing page, without signing in.

### Gating a feature

Add the feature's name to `PlanFeatures`, list it in the plans that include it, and put
`.RequireEntitlement(PlanFeatures.X)` on the endpoint. The assistant is the example:

```csharp
assistant.RequireEntitlement(PlanFeatures.Ai);
```

The endpoint must run in an organization (`RequireOrganization()`); the filter reads the plan of the
organization the request names.

### Counting usage

For a monthly quota, add the meter to `Meters` and call `Entitlements.TryUseAsync` before the work.
It adds to the month's counter only if the result stays within the limit, in one statement, so
requests at the same moment cannot pass the limit together. Give the usage back with `ReleaseAsync`
when the work does not happen after all:

```csharp
if (!await entitlements.TryUseAsync(Meters.Questions, 1, cancellationToken))
{
    return CourseProblems.QuestionLimitReached((await entitlements.PlanAsync(cancellationToken)).LimitFor(Meters.Questions));
}
```

A limit on how many of something exist at once (like `members`) is a count, not a counter: count the
rows and compare with `Plan.LimitFor`, as the invitation endpoints do. Counting and creating are two
steps, so two requests at the same moment can both pass: `CourseService` holds an
`IDistributedLock` per company (`CourseLimits`, which retries it for up to ten seconds) around the count and the save of a new course, and the video upload
accepts that two uploads at the same moment may both pass (see [findings.md](findings.md)).

Each such meter has an `ICountedMeter` that counts it: Ekin's `MemberSeats` (`Plans.cs`) for
`members`, and `CourseCount` and `VideoStorage` (`Features/Courses/CourseMeters.cs`) for `courses` and
`video-mb`, each counted in the company's own database. The billing page reports usage from there,
and asking for the usage of a meter without one fails loudly instead of showing another meter's
number. (Before 1.6.0 Ekin showed the seat count for every meter that is not monthly, and this app
counted the others itself.)

Both 402 answers carry the reason as extensions, so a client knows what to offer:

```json
{ "status": 402, "title": "Plan limit reached", "meter": "courses", "limit": 3 }
{ "status": 402, "title": "Not in your plan", "feature": "ai" }
```

### Feature flags by plan

The feature flag targeting context puts the organization's plan in the group `plan:<id>`, so a
flag can be on for `plan:team` only. See [feature-flags.md](feature-flags.md). Use this for trying
something out; a lasting difference between plans belongs in the plan's `Features`.

## Who may do what

| Endpoint | Who |
| --- | --- |
| `GET /v1/organizations/{id}/billing` | The organization's members: plan, status and this month's usage |
| `POST /v1/organizations/{id}/billing/checkout` | Owners |
| `POST /v1/organizations/{id}/billing/cancel` | Owners |
| `POST /v1/organizations/{id}/billing/portal` | Owners: a link to Stripe's customer portal for cards and invoices |
| `GET /v1/admin/organizations/{id}/billing` | Platform staff with `organizations.read` |
| `PUT /v1/admin/organizations/{id}/plan` | Platform admins with `billing.manage` |

Paying is an owner's decision, so admins of an organization cannot start or cancel a subscription.
Support sessions cannot either: those endpoints are marked `.NotWhileImpersonating()`.
A platform admin can put an organization on a plan by hand (a deal, a partner, a pilot) only while
no provider bills it; otherwise the next webhook would undo it, so the API answers 409.

## Stripe

### Set up

1. In the Stripe dashboard, in test mode, add a product with a recurring price for each plan you
   sell, and put the price ids (`price_…`) in `Billing:Plans:<plan>:StripePriceId`.
2. Put the secret key (`sk_test_…`) in `Billing:Stripe:SecretKey`; for development use
   `dotnet user-secrets set Billing:Stripe:SecretKey sk_test_… --project src/Training.Api`,
   and in compose `STRIPE_SECRET_KEY` in `.env`.
3. Add a webhook endpoint for `https://<your API>/v1/billing/webhooks/stripe` with the events
   `checkout.session.completed`, `customer.subscription.created`, `customer.subscription.updated`
   and `customer.subscription.deleted`. Put its signing secret (`whsec_…`) in
   `Billing:Stripe:WebhookSecrets:0` (`STRIPE_WEBHOOK_SECRET` in compose).
4. Set `SuccessUrl`, `CancelUrl` and `PortalReturnUrl` to pages of your web app. Turn on the
   customer portal in the dashboard (Settings, Billing, Customer portal).

On your machine, the [Stripe CLI](https://docs.stripe.com/stripe-cli) forwards test-mode events to
the API and prints the signing secret to use:

```bash
stripe listen --forward-to https://localhost:7080/v1/billing/webhooks/stripe
stripe trigger customer.subscription.updated
```

Without keys, Ekin's checkout answers 503; this app pays through the simulated provider instead.

### How it works

1. An owner calls `checkout` with a plan id. The API creates a Checkout Session for the plan's price,
   with the organization's id in the subscription's metadata, and returns its `url`. The client
   sends the person there.
2. Stripe calls the webhook. The API checks the `Stripe-Signature` header (HMAC-SHA256, at most five
   minutes old), drops an event it has seen before, then **reads the subscription from Stripe again**
   and stores what Stripe says now. Webhooks arrive out of order and get retried; reading the current
   state makes the order not matter.
3. The organization is on the plan whose price the subscription has while it is `active`,
   `trialing` or `past_due` (Stripe is retrying the card). Otherwise it is back on the default plan.
4. `cancel` sets `cancel_at_period_end`: the plan lasts until the paid period ends, then Stripe
   sends `customer.subscription.deleted`.

Rotate the webhook secret by adding the new one as `WebhookSecrets:1`, then removing the old one
once Stripe signs with the new one. Pin `Billing:Stripe:ApiVersion` to the version your webhook
endpoint uses so field names do not change under you.

### Tried in Stripe test mode

On 2026-12-29 the whole flow ran against a Stripe sandbox: the app created a real Checkout Session
for the Team price (subscription mode, $49 a month, the company's id as `client_reference_id` and
in the metadata); a subscription made with Stripe's test card stood in for paying on Stripe's page;
a webhook with a wrong signature answered 401 and a signed `customer.subscription.created` moved
the company to Team (`active`, provider `stripe`, the period end Stripe gave); `cancel` set
`cancel_at_period_end` at Stripe; and `portal` returned a customer portal link. The hosted pages
themselves were not opened, so the card form and the redirect back were not seen.

## Without Stripe: the simulated provider

With `Billing:Stripe:SecretKey` empty and `Billing:Simulated:Enabled` true (the default here),
`SimulatedBilling` takes Stripe's place, so the demo and a fresh clone can try paid plans:

1. `checkout` answers a URL of the web app, `/simulated-checkout?session=sim_cs_…&plan=team`, after
   storing the session like a Stripe one (who started it, for which company and plan).
2. That page asks for no card; its button calls `POST /v1/billing/simulated/{session}/pay`.
3. The pay endpoint finishes only a session the caller started, once, and applies an `active`
   subscription through the same `SubscriptionSync` a Stripe webhook uses, with provider
   `simulated` and a month's period. Anything else answers 404.

With Stripe keys set, the pay endpoint finds no simulated provider and answers 404, so the
simulated page can never give a plan away. `SimulatedBillingTests` covers all three.

## Data

Billing has its own context, `BillingDbContext`, with its own migrations
(`Data/Migrations/Billing`) and history table, in the main database whatever the tenancy:

| Table | Holds |
| --- | --- |
| `Subscriptions` | One row per organization that has one: plan, status, provider ids, period end |
| `UsageCounters` | One row per organization, meter and month |
| `BillingEvents` | The provider events already handled, so a retry does nothing |
| `CheckoutSessions` | Checkouts the API started, so a callback can only finish one of them |

Add a migration to it with
`dotnet ef migrations add <Name> --project src/Training.Api --context BillingDbContext --output-dir Data/Migrations/Billing`.

## Not here

Proration and plan changes inside a subscription (cancel and subscribe again), per-seat prices,
metered prices billed by the provider, invoices and tax are the provider's job. Stripe's portal
does most of it; for iyzico, use its merchant panel.
