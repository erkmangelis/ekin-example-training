# Company training: an Ekin example

Training for companies, built with [Ekin](https://getekin.dev) 1.5.0 (updated to 1.6.0) as an example and a lab test of
the template. Owners and admins make courses of video, reading and quiz lessons, publish them, and
make some required with days to finish; everyone in the company takes them, asks an assistant that
answers from the company's own lessons, and the team report shows who is behind. Each company has a
PostgreSQL database of its own, and pays for a plan through Stripe (or a simulated provider without
keys). The companies, people and lessons are made up.

What it had to do: [docs/needs.md](docs/needs.md). What fit in Ekin and what did not:
[docs/findings.md](docs/findings.md).

![My training, for a member of a sample company](docs/screenshots/my-training.png)

## Try it

With [Docker Desktop](https://www.docker.com/products/docker-desktop/) running, from this folder:

```bash
docker compose -f compose.demo.yaml up --build
```

Open <http://localhost:8080>. The first build takes a few minutes, and the first start downloads two
open models (about 2.8 GB) for the assistant. Every browser tab gets both sample companies of its
own, Larkspur Logistics and Juniper Dental Clinics, each in a new database, with their people,
courses, videos and progress. Pick who you want to be: Maya owns Larkspur and sees the course editor,
the team report and the plan; Priya is a member of both companies and switches between them at the
top. Take a quiz, ask the assistant, make a course required, move to a paid plan on the simulated
checkout. Required-course emails land in Mailpit at <http://localhost:8025>. Close the tab to start
fresh; a visit is erased after two hours by the app's own data deletion. Stop with `Ctrl+C`; nothing
is kept but the models. Port taken? `DEMO_PORT=8090 DEMO_STORAGE_PORT=9010 docker compose -f compose.demo.yaml up --build`.

| | |
| --- | --- |
| ![A video lesson](docs/screenshots/video-lesson.png) | ![A graded quiz](docs/screenshots/quiz.png) |
| ![The assistant](docs/screenshots/assistant.png) | ![Team progress](docs/screenshots/team-progress.png) |
| ![The course editor](docs/screenshots/editor.png) | ![Plans](docs/screenshots/plan.png) |

## What is in it

- **Courses** (`src/Training.Domain/Courses`, `src/Training.Application/Courses`,
  `src/Training.Infrastructure/Courses`, `src/Training.Api/Features/Courses`): a course is one Marten
  JSON document in the company's database; progress is EF Core rows next to it. Quizzes are graded on
  the server, and members never get the answers. A course can be published only when every lesson has
  its content (`CourseRules.PublishProblems`).
- **Required training**: owners and admins make a course required with days to finish; everyone gets
  an email once (a Hangfire job), and the course is overdue for whoever has not finished in time.
- **Videos**: uploaded through Ekin's file checks, converted by FFmpeg in jobs, played as MP4 from
  signed storage links; a lesson's video must be ready before the course can be published.
- **Assistant** (`POST /v1/assistant/questions`): published lessons are embedded into pgvector in the
  background; an answer uses only the company's lessons a member may take, names them, and counts
  against the plan's questions a month (given back when nothing was found).
- **GraphQL** (`/graphql`): the catalogue with the caller's progress, their learning and the team
  report for owners and admins.
- **Plans** (`Billing:Plans`): free, team ($49) and business ($199), limiting people, courses, video
  storage and questions. Owners pay through Stripe Checkout, or the simulated provider when
  `Billing:Stripe:SecretKey` is empty.
- **Web app** (`web/`): React, Vite and TypeScript, built into the API's `wwwroot`.
- **Demo** (`src/Training.Api/Demo/`): the per-visitor companies, off unless `Demo:Enabled` is true.

The rest of this file is Ekin's guide to the generated API, kept as it applies to this app.

## Run it

```bash
cp .env.example .env                 # set POSTGRES_PASSWORD
docker compose up -d db
dotnet user-secrets set ConnectionStrings:Default "Host=localhost;Database=app;Username=app;Password=<the same password>" --project src/Training.Api
dotnet run --project src/Training.Api
```

Open <http://localhost:5080/scalar> for the API reference. Health: `/health/live` and `/health/ready`.
[docs/api.md](docs/api.md) covers paging, filtering, concurrent edits and safe retries, and
[docs/background-work.md](docs/background-work.md) covers work that runs outside requests.
[docs/files.md](docs/files.md) covers uploads, downloads, signed links and file cleanup; run
`docker compose up -d storage` and set the storage keys in user secrets first.
[docs/media.md](docs/media.md) covers video and audio conversion, playback links and the limits on
uploaded files; install FFmpeg to run conversions and the tests locally.
[docs/document-store.md](docs/document-store.md) covers JSON documents with Marten.
[docs/ai.md](docs/ai.md) covers chat, streaming, usage limits and costs, and retrieval; run
`docker compose up -d ollama` and pull the models first.
[docs/outbound-http.md](docs/outbound-http.md) covers calling other services safely.
[docs/tenancy.md](docs/tenancy.md) covers organizations, invitations, the organization header, how
each organization's data is kept apart and each organization's settings, and
[docs/compliance.md](docs/compliance.md) the audit history, suspension, data export, deletion and
approvals.
[docs/billing.md](docs/billing.md) covers plans, feature gates and quotas, and paying for a plan.
[docs/graphql.md](docs/graphql.md) covers the GraphQL schema, its errors and safety limits.
[docs/architecture.md](docs/architecture.md) covers the project layout and the tests that keep
dependencies pointing the right way.
[docs/analyzers.md](docs/analyzers.md) covers the project's own code rules (EK0001 and on).
[docs/localization.md](docs/localization.md) covers answering in English, Turkish or another language,
and [docs/feature-flags.md](docs/feature-flags.md) turning features on and off without a deploy.

### Sign in

1. `POST /v1/auth/register` with `{ "email": "...", "password": "..." }`. A password needs 12
   characters or more, with a lower-case and an upper-case letter, a digit and a symbol (Identity's
   rules, set in `Features/Auth/AuthSetup.cs`), and must not be in a known data breach.
2. In Development the confirmation link is written to the console log. Open it.
3. `POST /v1/auth/login` returns an access token and a refresh token. Send `Authorization: Bearer <accessToken>`.
4. `POST /v1/auth/refresh` with the refresh token when the access token expires (after 60 minutes).

Two-factor sign-in with an authenticator app is built in: `POST /v1/auth/manage/2fa` returns a
shared key for the app, and the same endpoint with `{ "enable": true, "twoFactorCode": "..." }`
turns it on and returns recovery codes. After that, `/login` needs `twoFactorCode` or
`twoFactorRecoveryCode` as well.

Passkeys: a signed-in user calls `POST /v1/auth/passkeys/creation-options`, passes the result to
`navigator.credentials.create()`, and posts the credential to `POST /v1/auth/passkeys`. To sign in,
`POST /v1/auth/passkeys/request-options`, `navigator.credentials.get()`, then
`POST /v1/auth/passkeys/login`. Send cookies on both calls of each pair. If the frontend and the API
are on different hosts of one site, set `Passkeys:ServerDomain` to the site (for example `example.com`).

Browser frontends on the same site (for example a Next.js app on `app.example.com` calling
`api.example.com`) should use a cookie session instead of tokens:

1. `POST /v1/auth/login?useCookies=true`. The session cookie is HttpOnly, Secure, SameSite=Strict.
2. `GET /v1/auth/antiforgery`, then send its `token` in the `X-CSRF-TOKEN` header on every
   POST, PUT, PATCH and DELETE. Requests made with the cookie and without the token get 400.
3. `POST /v1/auth/logout` ends the session.

If the frontend calls the API from another origin, list it in `Cors:AllowedOrigins` and set
`Cors:AllowCredentials` to `true`. A frontend that proxies the API under its own origin needs neither.

Account security: passwords found in data breaches are refused; `GET /v1/auth/sessions` lists the
signed-in devices and `DELETE /v1/auth/sessions/{id}` ends one; changing the email, two-factor
settings, passkeys or API keys more than five minutes after signing in answers 403
`reauthentication_required` until the client posts the password to `POST /v1/auth/reauthenticate`.
Outside Development the app needs `DataProtection:Certificate`
(`bash scripts/dataprotection-certificate.sh`). Security events go to the `Training.Security` log
category. All of it: [docs/account-security.md](docs/account-security.md).

To get a confirmed `dev@example.com` user who owns the sample company Larkspur Logistics, set a password in user secrets before
the first run: `dotnet user-secrets set DevelopmentSeed:UserPassword "<password>" --project src/Training.Api`.


### Email

In Development, email is written to the console log (`Email:Transport` is `Log`). To see real
messages, start Mailpit and point the app at it, then open <http://localhost:8025>:

```bash
docker compose --profile mail up -d mailpit
dotnet user-secrets set Email:Transport Smtp --project src/Training.Api
dotnet user-secrets set Email:Smtp:Host localhost --project src/Training.Api
dotnet user-secrets set Email:Smtp:Port 1025 --project src/Training.Api
dotnet user-secrets set Email:Smtp:Security None --project src/Training.Api
```

In production, set `EMAIL_FROM` and the `SMTP_*` values in `.env`. The messages themselves live in
`src/Training.Api/Infrastructure/Email/EmailTemplates.cs`.

### Roles and permissions

Endpoints check permissions; roles grant them. `src/Training.Api/Features/Auth/Permissions.cs`
lists both: `admin` can do everything, `auditor` can read everything. Admin endpoints live under
`/v1/admin`, for example `GET /v1/admin/users`.
The roles are seeded by the migrations. Admins change a user's roles with
`PUT /v1/admin/users/{id}/roles`; the change applies from the user's next sign-in. To make the first
admin, add the role in the database:

```sql
INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT u."Id", r."Id" FROM "AspNetUsers" u, "AspNetRoles" r
WHERE u."NormalizedEmail" = upper('you@example.com') AND r."Name" = 'admin';
```

The development seed user `dev@example.com` is an admin.

### API keys

Scripts and other services call the API with a key instead of a user session. A signed-in user
creates one, and the response shows the key once:

```http
POST /v1/api-keys
{ "name": "Nightly export", "scopes": ["files:read"], "expiresInDays": 90 }
```

Send it as the `X-Api-Key` header. A key acts as its owner but only within its scopes
(`files:read`, `files:write`; only Ekin's file endpoints take a key), and it never reaches `/v1/api-keys` or `/v1/admin`. Only a SHA-256
hash is stored. `POST /v1/api-keys/{id}/rotate` issues a replacement and keeps the old key working
for `overlapHours` (default 0), and `DELETE /v1/api-keys/{id}` revokes it.
A key carries its owner's roles, so an endpoint whose policy also asks for a permission
(`AddUserOrKeyPolicy(name, scope, permission)`) takes the key only while its owner holds that
permission, and a locked-out owner's keys stop working.

### Profile and preferences

`GET /v1/me` returns the signed-in user's id, email, roles, permissions and profile, so a frontend
can shape its UI in one call. `PUT /v1/me/profile` replaces the profile: `displayName`, `timeZone`
(IANA, such as `Europe/Istanbul`), `locale` (such as `tr-TR`) and `theme` (`system`, `light` or
`dark`). Users without a saved profile get UTC, `en` and `system`.

## Test it

```bash
dotnet build
dotnet format --verify-no-changes
dotnet test
```

Integration tests start throwaway PostgreSQL and RustFS containers with Testcontainers, so Docker must be running.
`tests/Training.ArchitectureTests` fail when a project uses one it must not (see [docs/architecture.md](docs/architecture.md)).
CI (`.github/workflows/ci.yml`) runs the same commands with warnings as errors, then starts the
container and runs the k6 load test in `loadtest/` against it ([docs/load-testing.md](docs/load-testing.md)).
`.github/workflows/security.yml` and `codeql.yml` check for vulnerable packages, leaked secrets
and code flaws ([docs/security-scanning.md](docs/security-scanning.md)).

## Layout

```text
src/Training.Api/
  Program.cs              composition root
  Infrastructure/         options, ProblemDetails, OpenAPI, rate limits, CORS, security headers, telemetry,
                          health, languages, feature flags
  Infrastructure/Idempotency/  Idempotency-Key handling for retried writes
  Infrastructure/Http/    clients for other services: timeouts, retries, allowed hosts
  Infrastructure/Jobs/    background work: the scoped background loop and Hangfire jobs
  Infrastructure/Email/   email transports (SMTP, development log) and message templates
  Infrastructure/Storage/ private S3-compatible object storage and signed links
  Resources/              messages in English (Messages.resx) and Turkish (Messages.tr.resx)
  Features/Courses/       courses, lessons, videos, the assistant and required-course emails: endpoints and adapters
  Features/Files/         uploads (API, signed links, tus), checks, thumbnails, downloads, cleanup
  Features/Tenancy/       organizations, memberships, invitations, settings and the request's organization
  Features/Billing/       plans, entitlements, usage counters, subscriptions and the payment provider
  Features/GraphQL/       the GraphQL schema: catalogue, my learning and the team report
  Features/Ai/            model clients, usage limits and costs, chat, pgvector retrieval
  Features/Media/         video and audio conversion with FFmpeg, playback links
  Demo/                   demo-only: both sample companies per visitor
  Features/Auth/          ASP.NET Core Identity setup and email senders
  Data/                   AppDbContext, entity configuration, audit interceptor, migrations, development seed
  Features/Audit/         audit history endpoints
src/Training.Domain/          entities and business rules; depends on nothing
src/Training.Application/     use cases, contracts and ports (CourseService, ICourseStore); depends on Domain
src/Training.Infrastructure/  adapters for the ports: the Marten course store and the EF Core progress store
src/Training.Analyzers/  the project's own code rules, with code fixes in Training.Analyzers.CodeFixes
tests/Training.Api.UnitTests/
tests/Training.Api.IntegrationTests/
tests/Training.Analyzers.Tests/
tests/Training.ArchitectureTests/
loadtest/                 k6 load test
web/                      the web app (React, Vite, TypeScript)
```

Add a feature by putting its entity in Domain, its contracts and ports in Application, its stores in
Infrastructure and its endpoints under the Api's `Features/`, the way Courses is.

## Ship it

`docker compose up -d --build` runs the production image locally. [docs/deployment.md](docs/deployment.md)
covers the Raspberry Pi or VPS setup with HTTPS through a Cloudflare Tunnel.
[docs/database.md](docs/database.md) covers migrations, the migration bundle and backups, and
[docs/dapper.md](docs/dapper.md) hand-written SQL for a hot read path.

## Secrets

Nothing secret lives in the repository. Development uses user secrets; containers read environment
variables from `.env`, which git ignores. The app refuses to start when a required setting is
missing or invalid.

## Update from the template

`template-origin.json` records the template version and options this project was generated with.
With the [`ek` tool](https://github.com/erkmangelis/dotNET-Template/blob/main/docs/cli.md), run
`ek update` on a clean git working tree to take a newer template version's changes: it merges them
into your files, marks conflicts for review and never overwrites what you changed.
