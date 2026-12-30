# Findings: building company training with Ekin 1.5.0

This app is the sixth and last lab test of [Ekin](https://getekin.dev). It was picked to use the
options the first five never touched: the layered architecture, a database per organization, real
Stripe billing, media conversion, AI with retrieval, Marten documents and GraphQL, on top of
Identity, PostgreSQL, SMTP, Hangfire and S3 storage. The needs were written first
([needs.md](needs.md)), before looking at Ekin's options, so the project decided and the template
had to fit. Below is what fit, what was missing, what was in excess and what was confusing.

Findings marked **(repeat)** also came up in
[booking](https://github.com/erkmangelis/ekin-example-booking/blob/main/docs/findings.md), the
[support desk](https://github.com/erkmangelis/ekin-example-support-desk/blob/main/docs/findings.md),
[sensors](https://github.com/erkmangelis/ekin-example-sensors/blob/main/docs/findings.md),
[dispatch](https://github.com/erkmangelis/ekin-example-dispatch/blob/main/docs/findings.md) or the
[quiz](https://github.com/erkmangelis/ekin-example-quiz/blob/main/docs/findings.md), with which ones
in brackets. Everything else is **new**. Demo-only machinery is kept apart at the end, so it counts
neither for Ekin nor against it.

**The short answer: every option works, and Stripe works for real, but "a database per
organization" stops at the app's own tables.** The untouched output built and its CI passed. Media
conversion, retrieval, GraphQL and the Stripe provider all did their job with little code. The
one promise that did not hold is the one the customer pays for here: with `--tenancy database`,
Marten's documents and every module context (retrieval chunks with the lesson text, media records,
AI usage, billing) still go to the main database, shared by every company. The app moved Marten to
each company's database by hand; the module contexts are still shared.

Ekin 1.6.0 took up several of these findings; the app was then updated to it with `ek update`, the
way a user would. What that was like is in [Updating to Ekin 1.6.0](#updating-to-ekin-160) below,
and the findings it fixed are marked **(fixed in 1.6.0)**.

## The command and why

```bash
ek new Training --auth identity --db postgres --architecture layered --email smtp --jobs hangfire \
  --storage s3 --media --tenancy database --billing stripe --docstore marten --ai ollama --rag \
  --graphql --agents claude
```

| Option | Why |
| --- | --- |
| `--auth identity` | Staff are invited by email and sign in with a password; no single sign-on assumed. |
| `--architecture layered` | Course rules (publishing, grading, due dates) as pure, tested functions apart from the web. |
| `--tenancy database` | Larger customers' security reviews ask for their data in a database of its own. |
| `--billing stripe` | Companies pay monthly by card; the sandbox tested it for real. |
| `--storage s3`, `--media` | Uploaded training videos, converted for every browser and played through signed links. |
| `--jobs hangfire` | Video conversion and the "this course is now required" emails run off the request. |
| `--docstore marten` | A course is read and written whole, and new lesson kinds must not need a schema change. |
| `--ai ollama`, `--rag` | The assistant answers from the company's own lessons, with usage limits per plan. |
| `--graphql` | The catalogue with the caller's progress and the team report in one request each. |
| `--email smtp` | Invitations and required-course emails. |
| `--agents claude` | The build was done by an AI agent, and the AGENTS.md rules are part of what was tested. |
| Left out | SQL Server (Marten and pgvector need PostgreSQL), messaging (not allowed with database tenancy), real-time push. |

## Fine: what fit without a fight

- **The combination.** Thirteen options generated a project whose CI passed before a line changed,
  and the catalog's rules (database tenancy excludes messaging) were right.
- **Stripe, tested for real.** Against a Stripe sandbox the app created a real Checkout Session for
  the Team price, refused a webhook with a wrong signature (401), accepted a signed one and put the
  company on Team with Stripe's period end, cancelled at period end and opened the customer portal.
  Reading the subscription back from Stripe on every webhook, instead of trusting the event, made
  out-of-order delivery a non-issue. Only the hosted card page was not opened.
- **Media.** Upload, probe, FFmpeg to HLS and MP4 with a poster, signed playback links and cleanup
  worked as documented; the hostile-input fences (protocol allowlist, time limit, temp folder) cost
  nothing to keep.
- **Retrieval.** Chunking, embedding in a background loop and an organization filter on every query
  were all there. Feeding it from course events instead of Ekin's notes took one projection class.
- **AI limits and costs.** `AiCaller`, the per-call usage record and `AiLimitExceededException`
  made "50 questions a month on Free" a matter of configuration.
- **Database routing.** `TenantContext.Enter` and the connection interceptor did route every
  `AppDbContext` query to the company's database, migrations ran on every company database, and
  `DataDeletion` dropped a company's database whole.
- **Layered rules.** `CourseRules` as pure functions with unit tests, and the architecture tests
  catching a wrong reference, worked as intended.

## Missing: what had to be built by hand

- **Database tenancy for everything else.** Ekin's Marten setup is conjoined (one table, a tenant
  column) in the main database, and the retrieval, media, AI and billing contexts always use the
  main database. For this product that means lesson text (in retrieval chunks), video records and
  questions asked sit in tables shared by all companies. The app switched Marten to
  `MultiTenantedWithSingleServer`, one tenant per company database (`CompanyDocuments`); moving the
  module contexts was left out of a lab test. Ekin should either route them too or say plainly
  which data stays shared. **(docs fixed in 1.6.0:** `docs/tenancy.md` now says which data stays
  in the main database; the routing is still not built.**)**
- **Media for a team.** Media assets belong to the uploader (`OwnerId`), so a colleague cannot play
  or replace another admin's video, and uploads are not metered against the plan. The app wrapped
  media in `CourseVideos`, checked the company and counted megabytes against `video-mb` itself.
- **Organization roles on endpoints.** There is `RequireOrganization()` but no "owners and admins of
  this organization" filter; the app added `RequireCompany()` and `RequireEditor()`.
- **Who the members are.** `MemberResponse` has a user id and a role, no name or email, so a team
  report or an invite list cannot show people. The app reads them from the main database
  (`CompanyPeople`).
- **Plan prices.** Plans have no price, so a pricing page cannot show one; the app added
  `MonthlyPrice` and `Currency` to its plans. **(repeat: support desk)**
- **Simulated payments.** Without Stripe keys checkout answers 503, so a fresh clone or a demo cannot
  try a paid plan. The app added `SimulatedBilling`. **(repeat: support desk)**
- **Counted limits.** Entitlements only know monthly counters. "Three courses" and "500 MB of video"
  are counts of what exists; the app counts them itself (since 1.6.0 through Ekin's
  `ICountedMeter`, `CourseMeters.cs`, which also fixed the billing page showing the seat count for
  every such meter), and holds an `IDistributedLock` per company
  so two creates at once cannot both pass. `IDistributedLock` cannot wait for a lock, only skip, so
  `CourseLimits` polls it for up to ten seconds. The video limit has no lock: two uploads at the
  same moment can both pass.
- **A limit on companies.** Anyone signed in can create organizations, and with this tenancy each one
  is a new database. Nothing in Ekin caps it.
- **Copying a media asset.** There is no way to copy a converted video, so the demo converts its
  sample videos again for every visitor.

## Excess: what came along and was not needed

- **The notes example**, woven through about 150 places in the docs, the CI k6 load test
  (`loadtest/notes.js`) and Ekin's Marten example (checklists). Taking it out was the biggest single
  job. **(repeat: booking, support desk, sensors, dispatch)**
- **Soft delete.** Nothing in this app is soft-deleted once notes are gone; the filters and
  interceptor code stay unused.
- **Dependabot and the CI `.env`.** Dependabot would open failing version PRs, and the container job's
  `.env` lacked settings; both fixed in the second commit on main. **(repeat: all five)**

## Confusing: what cost time

- **Reading the main database after entering a company.** `OrganizationDirectory` and other main
  database reads silently hit the company's database once `TenantContext.Enter` ran, and found
  nothing. The rule ("read accounts and settings before entering") is in the docs, but an exception
  would have saved time.
- **Marten brings an erased company back.** In Marten's database-per-tenant mode, opening a session
  for a tenant whose database is missing runs `CREATE DATABASE`. A video job that had entered a
  company just before it was erased recreated its database, empty, after `DataDeletion` dropped it
  (seen on CI, where conversion is slower; Marten creates it only in an instance that has not met
  the company yet). `CompanyDocuments` now checks that the database exists
  before a session opens (`TenantDatabaseTests` reproduces it); a smaller window remains between the
  check and the session.
- **Startup migrations bring an erased company back too.** **(fixed in 1.6.0)** With `Database:MigrateOnStartup`, every
  instance that starts lists the companies and migrates each database, and EF Core's migrate creates
  a database that is missing. A company erased while another instance starts gets its database back,
  empty, and nothing removes it. Ekin's `TenantDatabases.MigrateAllAsync` now skips a database that
  is gone and drops it again if its company was erased while it ran. This, not Marten, was what CI hit
  in the end (the tests start many apps at once).
- **A connection pool per company database.** Every company database gets its own Npgsql pool, and
  Marten opens another per tenant, so connections grow with the number of companies, not with the
  load. The test suite peaked near 240 connections on a fast machine and ran past 300 on CI. Ekin's
  docs on database tenancy say nothing about it; a real deployment needs a pooler such as PgBouncer
  or a cap per pool. **(docs fixed in 1.6.0)**
- **Idempotency records live in the company database**, so a job must enter the company before
  `JobIdempotency.RunOnceAsync`, and a key used before entering is a different key.
- **Audit cannot see Marten.** Course changes are documents, which `AuditableEntityInterceptor`
  never sees, so a company's audit history leaves out its most important data.
- **GraphQL wants public types.** A resolver class that is `internal` (as AGENTS.md asks) needs an
  `ObjectType<T>` wrapper (`TrainingQueryType`); the error does not say so.
- **Enum spelling differs between the APIs.** REST answers `InProgress`, GraphQL `IN_PROGRESS`; the
  web client converts. Enums also needed JSON string converters. **(repeat: booking)**
- **Validation stops at the first level.** .NET's validation does not run a parent's
  `IValidatableObject` while a nested item has errors, so a course with a bad lesson does not also
  report "duplicate lesson". Not Ekin's code, but its docs present validation as complete.
- **A duplicate `OutboundHttp` key** **(fixed in 1.6.0)** in the generated `appsettings.json`; JSON tools keep only one,
  so a setting can vanish when the file is edited with a tool.
- **The breached-password check calls an outside API on every account creation.** Fine for real
  sign-ups, but it slows anything that creates accounts in bulk (seeding, the demo), and with the
  host blocked it fails open after retries.

## Updating to Ekin 1.6.0

Done on 2026-12-30 with `ek update` and [docs/upgrading.md](https://github.com/erkmangelis/dotnet-template/blob/main/docs/upgrading.md),
from a clean tree. `ek update` reported 9 files updated, 7 merged, 1 added (`ErasureOrderTests`) and
8 with conflict markers. Resolving them took about an hour; the build and the 522 tests then passed.
1.6.0 fixed two things this app had fixed itself (startup migrations that bring an erased company
back, and the billing page's counts), so most conflicts were the app's fix against the template's.
The two had landed on almost the same code, down to the test's name.

**What was hard:**

1. **The notes example comes back with every update.** The template's new tests merged without a
   conflict into `ApiKeyTests` and `BillingTests`, and use `ApiKeyScopes.NotesRead`,
   `Permissions.NotesReadAll` and `Meters.Notes`, which this app deleted with the rest of the notes
   example. The build fails until they are rewritten for the app's own scopes and meters
   (`FilesRead`, `AuditRead`, `Courses`). Taking the sample out was already the biggest job of the
   first build; now it costs something on every update as well. **(repeat: all six, new form)**
2. **Clean merges that duplicate.** The app had added a Dependabot rule for `dotnet-ef`; 1.6.0 adds
   the same rule a few lines higher, and the merge kept both. Harmless here, but `ek update` called
   the file merged, and only reading the diff shows it.
3. **Merged docs describe the template, not the app.** The new "what stays in the main database"
   part of `docs/tenancy.md` came in cleanly, saying Marten is conjoined and retrieval chunks hold
   the text of notes. Neither is true here (courses are in each company's database, chunks hold
   lessons), so it had to be rewritten by hand. Nothing flags a merged doc as wrong.
4. **A signature change spread over five conflicts.** 1.6.0 dropped three parameters from the
   billing page's `ResponseAsync`; the app had added two of its own to the same method, so every
   caller conflicted. Each was the same one-line choice.

**What went well:** the upgrade notes named every change that needed a look (enum names, the
`ICountedMeter` requirement, CI's `.env`), and following them was enough. `Entitlements` failing
loudly for a meter without an `ICountedMeter` is the right default, and the template's own test
(`Every_meter_that_is_not_monthly_has_its_own_count`) checks the app's meters too, with no change.
`DataDeletion`, the API key roles and the duplicate `OutboundHttp` key came in with no work.

**Workarounds removed:** the app's own guard in `TenantDatabases.MigrateAllAsync` and its
`ExistsAsync` (the template's are the same idea); `UsageCounters` and the per-meter switch in the
billing page, now two `ICountedMeter`s (`CourseMeters.cs`); the app's `dotnet-ef` Dependabot rule;
CI's own `EMAIL_FROM`/`SMTP_HOST` line (the template now points CI at the bundled Mailpit).
**Kept**, because 1.6.0 does not cover them: the Marten guard in `CompanyDocuments` (Ekin's Marten
is conjoined, so it has no such race), simulated payments and plan prices, `RequireCompany()` and
`RequireEditor()`, `CompanyPeople`, and the lock that `CourseLimits` polls.

## What a real training product still needs that this app does not do

Certificates, SCORM import, course versions that keep a learner's progress across edits, reminders
before a due date, single sign-on, and moving the module contexts into each company's database.

## Demo-only (not counted for or against Ekin)

So that every visitor can change anything without others seeing it:

- `Demo:Enabled` turns it on. `POST /v1/demo/visits` gives each visitor both sample companies, each
  a real company database copied from a migrated template (`CREATE DATABASE … TEMPLATE`), and eight
  people (one of them in both) with emails that exist only in that visit. Sign-up and creating companies are closed.
- Visits end after two hours (at most 40 at once, four a minute per IP); the sweep erases their
  companies and accounts through Ekin's own `DataDeletion`.
- Without Stripe keys the simulated provider takes payments, so the plan page can be tried.
- The Ekin bar on top and its "How it's built" panel.

All of it lives in `src/Training.Api/Demo/` and `web/src/demo/`, and a real deployment leaves it off.
