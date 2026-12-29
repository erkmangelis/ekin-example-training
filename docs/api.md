# API conventions

How the endpoints behave, using courses as the example. Follow the same rules when you add a feature.

## Versions

The version is the first path segment: `/v1/courses`. Each version has its own OpenAPI document
(`/openapi/v1.json`), and the API reference at `/scalar` lists it. Every response names the versions
its endpoint serves in `api-supported-versions`. The app has one version; Ekin's example second
version (`GET /v2/notes`) went with its notes.

A new version exists only for a breaking change: removing or renaming a field, changing a type or a
status code. Adding a response field or an optional request field ships in the current version.
CI holds you to this: on a pull request, the `api-compatibility` job compares each version's OpenAPI
document with the base branch's and fails on a breaking change (see `docs/security-scanning.md`).

To change an endpoint in a new version:

1. Add the version to `ApiVersions` and its document to `ApiVersions.Documents`.
2. Serve the feature's group in both versions (`api.MapVersionedGroup(ApiVersions.V1, ApiVersions.V2)`).
3. Map the old handler with `.MapToApiVersion(V1)` and the new one with `.MapToApiVersion(V2)`, each
   with its own `WithName`.

When a version is on its way out, mark it with `.HasDeprecatedApiVersion(...)` so responses list it in
`api-deprecated-versions`, tell clients the date, and remove it only after that date.

## Lists

A company has tens of courses, not thousands, so `GET /v1/courses` returns them all, newest change
first, and the GraphQL `courses` field does the same with each course's progress. Ekin's paging,
filtering and sorting helpers (`Paging`, `SortFields<T>`) are still in `Training.Application/Common` for a list
that grows: declare its sortable fields with `SortFields<T>`, so a client can never order by a column
you did not choose.

## Concurrent edits

A course is read and written whole. `GET /v1/courses/{id}/draft` returns it with a `version`, and
`PUT /v1/courses/{id}` must send that `version` back. When someone saved the course in between, the
request answers 409 ("Course changed") and changes nothing: read it again, reapply the change and
retry. The check is Marten's own optimistic concurrency, so two saves racing between the server's
read and write fail too.

## Quiz answers and progress

`POST /v1/courses/{id}/lessons/{lessonId}/quiz` takes the chosen option of each question in order
and answers with the score, whether it passed and which answers were right. The course a member
reads (`GET /v1/courses/{id}`) never carries the right answers, so they cannot be read from the page.
`…/complete` marks a reading done and `…/watch` records how far a video was watched (done from 90%).

## Retries: idempotency keys

`POST /v1/courses` accepts an `Idempotency-Key` header, any unique value such as a UUID. Send the same
key when you retry after a timeout or a dropped connection:

| What happens | Answer |
| --- | --- |
| The first request finished | Its response again, with `Idempotent-Replayed: true`. Nothing runs twice. |
| The first request is still running | 409. Retry a little later. |
| The key was used for a different request | 422. Use a new key for a new request. |
| The first request failed with a 5xx | Nothing was kept, so the retry runs normally. |

Keys belong to the caller who sent them and are kept for 24 hours (`Idempotency:RetentionHours`).
With database tenancy they are kept in the company's own database, like the course they made.
To make another endpoint retry-safe, add `.WithIdempotency()` to it. PUT and DELETE need no key:
repeating them gives the same result.
