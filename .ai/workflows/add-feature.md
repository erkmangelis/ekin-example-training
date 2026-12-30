# Workflow: add a feature

A recipe for a new feature with endpoints, storage and tests. Courses is the worked
example (`Training.Domain/Courses`, `Training.Application/Courses`, `Training.Infrastructure/Courses`,
`Training.Api/Features/Courses`); copy its shape rather than inventing a new one.

1. **Agree on the behaviour.** Write down the endpoints (method, route, request, response, error
   cases) and who may call them before writing code. If the request is unclear, ask.
2. **Place the parts.** The entity goes in `src/Training.Domain`, contracts and ports in
   `src/Training.Application`, the EF Core adapter in `src/Training.Infrastructure`, endpoints in
   `src/Training.Api/Features/<Feature>/`. Register them in `src/Training.Api/Program.cs`.
3. **Contracts.** Request records list only what a client may set, with DataAnnotations for
   validation. Responses never expose the entity itself.
4. **Endpoints.** Map them on a versioned group, return `TypedResults`, and answer errors with
   ProblemDetails whose text has an entry in `Resources/Messages.resx`.
5. **Access.** Require authorization. Check who may act in the service (as
   `CourseService` does with `CourseActor`) and answer 404 for data the caller may not see. Admin actions need a
   permission in `Permissions.cs`.
6. **Storage.** Add the entity's configuration and a migration (`.ai/workflows/add-migration.md`).
   If organizations own it, implement `ITenantOwned` and call `RequireOrganization()` on its group.
7. **Tests.** Integration tests for the happy path, validation errors and forbidden access; unit
   tests for logic without HTTP. Follow `tests/AGENTS.md`.
8. **Docs.** Describe the feature where users of the API will look (`README.md` or a page in
   `docs/`), and update these agent files if the feature brings a rule others must follow.
9. **Check.** Run the commands in the root `AGENTS.md` and report the results.
