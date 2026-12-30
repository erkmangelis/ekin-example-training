# GraphQL

The training's read side is also a GraphQL API at `POST /graphql`, for pages that want to choose the
fields they get in one round trip. It is built with [Hot Chocolate](https://chillicream.com/docs/hotchocolate)
16 (MIT). Every change still goes through REST and `CourseService`; GraphQL only reads, through the
same service, so what a caller may see is the same whichever API they use.

```graphql
{
  courses {
    course { id title required dueAt lessonCount }
    myProgress { percent state overdue }
  }
  report {
    completionPercent
    people { name role completed overdue courses { courseId percent state } }
  }
}
```

Send the same bearer token as for REST, and the company in `X-Organization-Id`. The fields:

- `courses`: the company's courses with the caller's progress in each (drafts too, for owners and admins).
- `myLearning`: the published courses the caller has started or must take, required ones first.
- `report`: every member's progress in every published course and the share of required training
  done. Owners and admins only.

The resolvers (`TrainingQueries.cs`) return records made for clients (`CourseCard`, `CourseProgress`,
`PersonProgress`), never the course documents, so a quiz's answers or an author's id can't be asked
for. The internal resolver class is wrapped by `TrainingQueryType`, an `ObjectType<T>`: Hot Chocolate
does not infer the schema of an internal class on its own. Enum values are upper case here
(`PUBLISHED`, `IN_PROGRESS`) where REST says `Published` and `InProgress`.

## Errors

Failures are GraphQL errors with a code in `extensions.code`:

| Code | When |
| --- | --- |
| `COMPANY_REQUIRED` | The request names no company, or a personal organization |
| `EDITORS_ONLY` | `report` asked for by a member who is not an owner or admin |
| `AUTH_NOT_AUTHENTICATED` | No valid token (other `AUTH_` codes for other refusals) |

## Safety limits

- Queries deeper than `GraphQL:MaxDepth` (8) are refused before they run.
- Introspection is on only in Development, so production doesn't hand out its schema. Clients
  generate their types from the schema you export in development
  (`curl http://localhost:5080/graphql?sdl`, also off elsewhere).
- Exception details are only sent in Development.
- Rate limits apply as for REST. Uploads over GraphQL (multipart requests) are off.

## Nitro, the in-browser IDE

In Development, opening `/graphql` in a browser shows Nitro, ChilliCream's GraphQL IDE. It is turned
off elsewhere. Note its licence: every Hot Chocolate server package depends on `ChilliCream.Nitro.App`,
which is under the [ChilliCream License 1.0](https://chillicream.com/licensing), free to use but not an
OSI open-source licence. Hot Chocolate itself, the server code that runs your queries, is MIT. Check
that this fits your organization's policy; the package can't be left out.

## Why no subscriptions

Real-time updates are what the template's `--realtime` option is for (hubs, server-sent events
and WebSockets, with backplanes and authorization that work across instances). GraphQL subscriptions would be a second way
to do the same thing, so they are left out. Add them with Hot Chocolate's Redis subscription provider
if your clients need them.

## Execution

Resolvers run one after another in a request-scoped DI scope (`ExecutionStrategy.Serial`), because
they share one `DbContext` and one Marten session, both opened for the caller's company.
