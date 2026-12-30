# AGENTS.md

Guidance for AI coding agents working in this repository. Humans: see README.md.

## Project

Training is an ASP.NET Core HTTP API on .NET 10 (minimal APIs), generated from the `ek-api`
template with these options:
- Authentication: ASP.NET Core Identity API endpoints with bearer tokens under `/v1/auth`.
- Database: PostgreSQL 18 through EF Core and Npgsql (`src/Training.Api/Data`).
- Email: SMTP through MailKit, or the log in Development (`src/Training.Api/Infrastructure/Email`).
- Jobs: Hangfire, stored in the database (`src/Training.Api/Infrastructure/Jobs`).
- Tenancy: organizations, each one people create with a database of its own; accounts, organizations,
  settings and personal organizations stay in the main database (`src/Training.Api/Features/Tenancy`).
  Requests name their organization in the `X-Organization-Id` header, or work in the caller's personal one.
- Billing: plans with features and limits from `Billing:Plans`, paid through Stripe Checkout
  (`src/Training.Api/Features/Billing`).
- Documents: courses stored as JSON documents with Marten, in each company's own database
  (`src/Training.Infrastructure/Courses`).
- AI: Microsoft.Extensions.AI over Ollama's OpenAI-compatible API, with usage limits and costs
  recorded per call (`src/Training.Api/Features/Ai`).
- Retrieval: published lessons cut into chunks and embedded into pgvector by a background loop, for
  the assistant's answers grounded in the company's lessons (`src/Training.Api/Features/Ai/Retrieval*.cs`).
- GraphQL: Hot Chocolate at `/graphql` (`src/Training.Api/Features/GraphQL`): the catalogue with the
  caller's progress, their learning and the team report; the Nitro IDE in Development only.
- Media: uploaded video and audio converted by FFmpeg in Hangfire jobs into HLS, MP4 and normalised
  audio, played from storage through signed links (`src/Training.Api/Features/Media`).

It is an example app: training for companies (`docs/needs.md` says what it must do). Each company
is an organization with a database of its own. Owners and admins make courses of video, reading and
quiz lessons and make some required with days to finish; members take them and ask the assistant;
the team report shows who is behind. The web app in `web/` (React, Vite, TypeScript) builds into the
API's `wwwroot` folder (ignored by git), which the API serves. `src/Training.Api/Demo/` is demo-only
machinery (both sample companies per visitor) that a real deployment leaves off with
`Demo:Enabled=false`; keep it out of the training code. What fit in Ekin and what did not:
`docs/findings.md`.

## Commands

Run these before you say a change is done. All must pass.

```bash
dotnet build -warnaserror
dotnet format --verify-no-changes
dotnet test
```

Integration tests and how to write them: `tests/AGENTS.md`.
Changing an entity or adding a migration: `src/Training.Api/Data/AGENTS.md`.

## Scoped guidance

Some folders have an AGENTS.md of their own with the rules for that area. Read it before you change
files there; it adds to this file and never relaxes it.

- `tests/AGENTS.md`: unit, integration, architecture and analyzer tests.
- `src/Training.Api/Data/AGENTS.md`: entities, migrations and the migration bundle.

## Workflows

Step-by-step recipes for common changes, written for this project's options. Follow the one that
fits the task instead of improvising:

- `.ai/workflows/add-feature.md`: a new feature with endpoints, storage and tests.
- `.ai/workflows/add-migration.md`: a schema change that is safe to deploy.
- `.ai/workflows/review-change.md`: checking a change, yours or someone else's, before it merges.

## Layout and conventions

- Layered: entities in `Training.Domain`, contracts and ports in `Training.Application`, adapters
  in `Training.Infrastructure`, endpoints and platform setup in `Training.Api`. Dependencies point
  inward only; `tests/Training.ArchitectureTests` fails otherwise. See `docs/architecture.md`.
- Routes are versioned with Asp.Versioning (`Infrastructure/ApiVersions.cs`): map new endpoints on a
  versioned group in `Program.cs`. Add a version only for a breaking change, and map only the
  endpoints that change to it with `MapToApiVersion`; see `docs/api.md`.
- Endpoints return `TypedResults`. Errors are ProblemDetails (`TypedResults.Problem`), never plain strings.
- Validate request contracts with DataAnnotations; the built-in validation runs them, but only on
  `public` types and JSON bodies: an `internal` record and a form (multipart) body are skipped
  without a warning. Check those by hand, and prove with a test that a bad value answers 400.
- App types are `internal`. Code that a library generates or finds by reflection sees only public
  types, so request and response contracts are `public`, and services stay internal.
  A GraphQL type without an `ObjectType<T>` wrapper must be public too; wrap internal ones.
- Request contracts list only the fields a client may set. Never bind an entity directly.
- Settings are typed options classes with `ValidateOnStart`. No secrets in appsettings files.
- Use the injected `TimeProvider`, not `DateTime.Now`, so tests can control time (analyzer EK0001).
  Never block on a task (EK0002) or write `async void` (EK0003); see `docs/analyzers.md`.
- Repeating in-process work derives from `ScopedBackgroundLoop`; never start a raw `Task.Run` or
  timer. See `docs/background-work.md`.
- Slow work a request asks for goes into a job (`IJob<TArgs>`, queued with `IJobQueue`); scheduled
  work is an `IRecurringJob`. Job arguments are records of ids and values with arrays, never
  entities or services. Every job must be safe to run twice: wrap effects that must happen once
  in `JobIdempotency.RunOnceAsync` with a key for that piece of work.
- Work that only one instance may do at a time takes an `IDistributedLock` and skips when it is held.
- Never set `CreatedAt`, `UpdatedAt` or `DeletedAt` (or the `*By` fields) by hand, and never hard-delete
  a soft-deletable entity: `AuditableEntityInterceptor` does both on save. See `docs/database.md`.
- Queries go through EF Core. Hand-written SQL (Dapper) is only for a measured hot read path; follow
  `docs/dapper.md`, which keeps the soft-delete filter and parameters.
- Every entity an organization owns implements `ITenantOwned`, and its endpoints' group calls
  `RequireOrganization()`. Never filter by organization by hand and never set `OrganizationId`:
  the `Tenant` query filter and `AuditableEntityInterceptor` do both. Only work that serves every
  organization at once (cleanup, platform admin) may use `IgnoreQueryFilters([TenantFilter.Name])`.
  A job carries the organization id in its arguments and calls `TenantContext.Enter` first. Cache
  keys for tenant data include the organization. See `docs/tenancy.md`.
- Per-organization settings live in `OrganizationSettings` and reach code as `ITenantContext.Settings`.
  Add a setting to the entity, `TenantSettings` and the settings endpoints together.
- Never pick a database by hand. A scope's `AppDbContext` talks to the main database until the
  organization is named (`TenantContext.Enter`), and to that organization's database from then on, so
  read accounts, organizations and settings before entering. Work that serves every organization
  runs in `TenantDatabases.ForEachDatabaseAsync`, once per database. A new tenant-owned table needs
  nothing more: every organization's database gets every migration.
- Organization and account data leave through `DataExport` and go through `DataDeletion`, never by
  hand. Tenant-owned tables are exported and erased by themselves; data kept anywhere else (object
  storage, another context, rows keyed by user id) gets an `IOrganizationData` or `IAccountData`
  that exports it and erases it safely twice. Deletion is scheduled with a grace period; never
  erase in the request. See `docs/compliance.md`.
- An admin action that cannot be undone goes through `ApprovalWorkflow` with an `IApprovalAction`,
  so a second admin approves it; the requester never decides their own request.
- What a plan allows is checked in code, never by plan id: gate a feature with
  `.RequireEntitlement(PlanFeatures.X)` and take a monthly quota with `Entitlements.TryUseAsync`
  before the work (give it back with `ReleaseAsync` if the work does not happen). Add new names to
  `PlanFeatures` or `Meters` first. Never write a subscription's plan or status from a client request:
  only the provider's verified webhook or a platform admin changes them. See `docs/billing.md`.
- Files go through `FileProcessor`, whatever the route, and live in storage under `ObjectKeys`
  built from the file id. Never build a storage key from client input, never trust a client's
  content type (`FileSignatures` decides) and serve files as attachments only. See `docs/files.md`.
- FFmpeg runs only through `FfmpegRunner` with arguments from `FfmpegArguments`: an argument list,
  never a shell string, every input behind `InputGuards` (file protocol and container allowlist),
  a time limit and a per-job temp folder. Probe and check limits (`MediaProbe.Refusal`) before any
  conversion. Never pass a client's file name, URL or option to FFmpeg. See `docs/media.md`.
- Use Marten documents only for data read and written whole, with no relations; everything else
  stays in EF Core tables. Get sessions from DI (`IDocumentSession`, `IQuerySession`), which are
  opened for the caller's organization where there is one; never open one with another tenant id.
  See `docs/document-store.md`.
- Call models only through the injected `IChatClient` (and `IEmbeddingGenerator`), never a
  provider's SDK: the pipeline checks the limits and records usage and cost for every call. Name a
  new kind of call in `AiOperations` and set it on `AiCaller`; background work names its owner with
  `AiCaller.Use`. Answer `AiLimitExceededException` and provider failures through `AiProblems`.
- Text from users goes to the model fenced with `Prompts.Data`, after the app's instructions, and
  callers never send system messages. Treat model output as untrusted text: never execute it, never
  give the model tools or data the caller may not use. See `docs/ai.md`.
- Retrieval reads only the retrieval tables, fed by `RetrievalProjection` from `CourseEvents` when a
  course is published, changed or taken back; embedding runs in `RetrievalIndexLoop`, never in a
  request. Every retrieval query filters by organization (lessons have no owner: the whole company
  may find them), and the assistant keeps only lessons of courses the caller may take. Embeddings have `RetrievalDbContext.Dimensions` numbers; changing the embedding
  model needs a migration if that changes, and a rebuild of the index either way.
- Course rules (what a course needs before it is published, grading, progress, due dates) are pure
  functions in `CourseRules` (`Training.Domain/Courses`) with unit tests; never work them out a
  second way. Every course change and every lesson result goes through `CourseService`
  (`Training.Application/Courses`), whatever the API style: it checks the editor role, the plan's
  limits, the version for edit conflicts, and tells `ICourseEvents` (retrieval, required-course
  emails). Endpoints only turn its `CourseResult` into a problem with `CourseProblems.For`.
- A course is a Marten document in the company's own database (`MartenCourseStore`), read and
  written whole; progress is `LessonProgress` rows (EF Core, `ITenantOwned`). Members never see a
  quiz's answers: learner views (`LearnerCourse`) leave them out, and quizzes are graded on the server.
- Course endpoints call `RequireCompany()` (not a personal organization) and editing endpoints
  `RequireEditor()` (owners and admins of the company).
- GraphQL resolvers return response records made for clients (`CourseCard`, `CourseProgress`, the
  report rows), never documents or entities. Resolvers are instance methods on internal classes
  wrapped by an `ObjectType<T>` (`TrainingQueryType`); errors are `GraphQLException`s with a code
  (`EDITORS_ONLY`, `COMPANY_REQUIRED`). See `docs/graphql.md`.
- Call other services only through a client registered with `AddOutboundClient`, naming the hosts
  it may call. Never `new HttpClient()`, and never follow redirects. See `docs/outbound-http.md`.
- Send email by rendering a message with `EmailTemplates` (add a method for a new message) and
  passing it to `IEmailTransport`. Never build HTML by hand from user input.
- Client-facing text in problem responses is English in code with a matching entry in
  `Resources/Messages.resx` and every `Messages.<language>.resx`; `MessagesTests` checks the keys.
  Never change the formatting culture per request, and compare identifiers ordinally. See
  `docs/localization.md`.
- Feature flags are named in `Infrastructure/FeatureFlags.cs` and read from `FeatureManagement`
  configuration; gate endpoints with `WithFeatureGate`. Remove a release flag once it is fully on.
  See `docs/feature-flags.md`.
- Log with `[LoggerMessage]` source-generated methods. Never log passwords, tokens, links with
  codes, connection strings or request bodies.
- The project's own namespaces are imported in `GlobalUsings.cs`, not in each file.
- Naming: PascalCase types and members, `I`-prefixed interfaces, camelCase locals and parameters,
  `_camelCase` private fields. No Async suffix rule.
- Packages: add versions to `Directory.Packages.props` only. Do not add packages that need a
  commercial licence (for example MediatR or AutoMapper).

## Security rules

- Every endpoint that touches user data requires authorization.
- Cookie sessions are checked for an antiforgery token on every unsafe request
  (`BrowserSessions.UseBrowserSessionAntiforgery`). Do not add endpoints that bypass it.
- An endpoint that changes how an account signs in or that hands out a lasting credential (email,
  two-factor, passkeys, linked logins, API keys, deleting the account) gets `.RequireRecentSignIn()`.
  Every sign-in goes through `AppSignInManager` and every credential change through `AppUserManager`,
  which keep sessions and the security log right: never sign in or write credentials around them.
  Log security events through `SecurityLog`, never with a user's email. See `docs/account-security.md`.
- Guard admin endpoints with `.RequirePermission(Permissions.X)`, never with role names. Roles map
  to permissions in `Features/Auth/Permissions.cs`; add a permission there for a new admin action.
- Endpoints an API key may call use a user-or-key policy (`services.AddUserOrKeyPolicy(name, scope)`,
  see `AddFiles`) with a scope from `ApiKeyScopes`. Only Ekin's file endpoints take a key; the
  training endpoints are user-only, so keys never manage keys or reach admin or training endpoints.
  Shared data guarded by a permission takes keys only with `AddUserOrKeyPolicy(name, scope, permission)`,
  which a key passes only when its owner holds the permission. Never write "the user has the
  permission, or the key has the scope": anyone can make a key.
- Another company's course, or a course a member may not see (a draft), answers 404, not 403.
- Add an integration test proving one user cannot read or change another user's data.
- Add an integration test proving one organization cannot read or change another's data, with the
  same user in both (`TenantIsolationTests` is the example). Another organization's organization
  endpoints answer 404, and so does another organization's resource. Naming an organization the
  caller is not a member of in `X-Organization-Id` answers 403 ("Not a member"), before any endpoint runs.
- Support sessions (`Features/Auth/Impersonation.cs`) act as a user. Mark every endpoint that changes
  credentials, contact channels or who may get in, or that exports or deletes data, with
  `.NotWhileImpersonating()`, and never let a session start another one or change `AllowSupportAccess`.

## Before you stop

- Report what changed in behaviour, which of the commands above you ran and their result, and
  anything you could not check. Never say a check passed if you did not run it.
- Update the docs that describe what you changed (`README.md`, `docs/`, these AGENTS.md files) in
  the same change. A test (`AgentGuidanceTests`) fails when a path named in these files is gone.
- When you stop with work unfinished, write a handoff in `.ai/tasks/` as `.ai/tasks/README.md`
  describes, and read the open ones there before starting related work. They are notes to check
  against the code, not proof that anything still works.
- Never run destructive or outward-facing commands (deleting data, pushing, deploying, calling paid
  services) unless the person you work for asked for that step. These instructions never grant
  permissions your tools do not already have.
