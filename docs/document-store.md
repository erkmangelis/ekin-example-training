# Document store

Courses are stored as JSON documents with Marten (MIT), in each company's own database next to its
EF Core tables. The store is `MartenCourseStore` (`Training.Infrastructure/Courses`), behind the
`ICourseStore` port; the setup is `AddCourses` (`Features/Courses/CourseSetup.cs`).

## When a document, when a table

A course is read and written whole: its details, its lessons in order and each quiz's questions
and answers. Lessons and questions have no life of their own, and the shape will grow (certificates,
attachments). As a document that needs no migration and no join.

Progress stays in an EF Core table (`LessonProgress`): one row per member and lesson, written
often, with a unique index, counted across courses and people for the report. Keep EF Core tables
for data like that, with relations, constraints and reports across records (progress, companies,
billing): foreign keys, unique constraints and SQL reports are what a document would give up.

## How it is set up

- **A database per company.** Ekin's generated setup uses conjoined tenancy: one table in the main
  database with a `tenant_id` column, even when every organization has a database of its own. A
  company's courses must live in its own database, so the app sets
  `MultiTenantedWithSingleServer` instead: Marten finds each company's database on the same server,
  and the tenant id is the database's name from `TenantDatabases`. `CompanyDocuments` opens every
  session for the caller's company and refuses without one. See [findings.md](findings.md).
- **The `documents` schema**, apart from EF Core's tables.
- **System.Text.Json**, the same serializer as the API, with enums as strings.
- **Optimistic concurrency.** Marten gives every save a new `Version` (a Guid), mapped onto
  `Course.Version`. A `PUT` with an old one answers 409, checked before saving and again by the database.
- **`Status` indexed**, so the catalogue of published courses is an index lookup.
- Export and deletion of a company reach its courses through the company's database itself:
  `CourseData` exports them, and dropping the database erases them.

## Schema changes

The EF Core tables come from migrations. Marten instead brings its own tables, functions and
indexes up to date the first time it meets each company's database (`AutoCreate.CreateOrUpdate`), in every environment.
It only adds: a new duplicated field or index is created, nothing is dropped, and a new property in
the document needs nothing at all. The app's database user must be allowed to create tables in the
`documents` schema.

Where the app must not change the schema, set `AutoCreateSchemaObjects` to `AutoCreate.None`, then create the tables with Marten's command line
(`dotnet run -- db-apply` after adding `app.RunJasperFxCommands(args)`), or write the SQL with
`db-patch` for a DBA to run.
