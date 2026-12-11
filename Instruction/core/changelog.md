---
description: "Release notes of the 11.0 line: what each preview added or changed. Read with upgrading.md to tell whether an API is new, renamed or gone."
---

# Changelog

## 11.0.0-preview.4

- New guide `entities.md`: entities in our style (naming, the value object per column, a provider-generated `Guid`
  key, UTC `…At` times, a status enum instead of deleting rows) and which indexes to add or leave to EF Core.
- The core guides also apply to `*DatabaseContext.cs` files, not only `*DbContext.cs`.
- Fixed:
  - `UpsertAsync` decides insert or update by the stored row (soft-deleted ones included), writes owned types and
    inserts only the given row, not the graph it holds.
  - `DeleteAsync(entity)`/`DeleteAsync(id)` return `false` for a row that does not exist (also one deleted between the
    lookup and the save) instead of throwing `DbUpdateConcurrencyException`; a changed concurrency token still throws.
  - A stored `Culture` or `Color` that no longer parses reads as `Culture.Empty`/`Color.Transparent` instead of
    failing the query.
  - `Background` startup migrations: stopping the host cancels a migration still running and waits for it.
  - `AddDatabaseExtension` twice for one type: the last registration wins for every lookup.
  - `AddDbContextSqlServer`/`AddDbContextPostgreSql` called alone bind the `Database` section.
- Faster reads: `IMappingService` is resolved once per repository, `.Extension(navigation, ...)` paths are parsed once
  per query and the extensions of a read share one DI scope, the `OnlyDeleted()` predicate and the page tie-breaker
  are built once, and a query without collections skips the splitting lookup.
- Pages that skip rows are read keys first: a subquery selects the page's primary keys (`OFFSET @Skip`/`FETCH @Take`
  from the nearer end) and the outer query loads those rows with the includes and the projection. The middle page of
  500,000 filtered rows (SQL Server LocalDB, covering index) went from about 450 ms to 70 ms, the count included.
  Entities without a single-column key are paged as before.
- API (see upgrading.md): `RestoreAsync` is a `SoftDeleteExtensions` extension for `ISoftDeletable` entities;
  `IMappingService.MapList` returns a non-null list; `MigrationOptions` is `ContextMigrationOptions`; the SQL Server
  `ServiceCollectionExtensions` is `SqlServerServiceCollectionExtensions`; `DatabaseException` has one constructor;
  `AddDbMigrationSqlServer` is removed; the typed repositories keep two constructors; helpers that only the library
  used are internal (`AddDbOptions*`, `To*ConnectionString`, `RepositoryContext.CreateContext()`,
  `PassThroughMappingService`, `SoftDeleteBehavior`). `AddDatabaseExtension` no longer carries
  `[RequiresDynamicCode]`.
- The core package no longer references `Microsoft.Extensions.Hosting` (the hosting abstractions it uses are part of
  the framework).
- `GetAsync` and `GetFirstAsync` (and their `<TDto>` forms), one operation under two names, are
  `FirstOrDefaultAsync`, as in LINQ and EF Core. The old names are compile errors (`CS0619`) that name it.
- `SetPrefix`, `IgnoreExtensionProperties`, `UseZonitValueObjectConventions` and `UseZonitSoftDeleteFilter` are one
  class for every provider, `ZonitModelBuilderExtensions` in `Microsoft.EntityFrameworkCore`, so a DbContext file needs
  no Zonit using for them. The copies in `Zonit.Extensions.Databases.SqlServer.Extensions` and
  `Zonit.Extensions.Databases.PostgreSql.Extensions` are gone (the SQL Server namespace keeps the
  `UseZonitValueObjects` compile error).
- Docs: the `Culture` column's 10-character limit, DTO mapping, and a shorter Readme (upgrade notes in upgrading.md,
  telemetry tables in migrations.md). upgrading.md has one section from preview.1 to preview.4, with the error code
  and the search (and, for the rename, the replace) command for each change.

## 11.0.0-preview.3

- The packages install these AI-assistant docs into the consuming repository at build time: `.zonit/extensions/databases/`,
  the `zonit-extensions-databases` Claude skill, a `CLAUDE.md` block, Cursor rules and Copilot instructions. Each
  package ships only its own docs. Knobs: `ZonitDbInstructions`, `ZonitDbEditors`, `ZonitDbInstructionsRoot`,
  `ZonitDbInstructionsAnchor`.
- No API change.

## 11.0.0-preview.2 (2026-12-11)

- Pages: `ToPageAsync`/`ToLastPageAsync` on an ordered query return `Page<T>`.
- `.Extension(navigation, property)` loads extension properties of included related entities.
- `Zonit.Extensions.Databases.Testing`: `TestDatabase<TContext>` on SQLite in memory or a real server.
- `Zonit.Extensions.Databases.PostgreSql`, sharing the EF Core layer (`Zonit.Extensions.Databases`) with SQL Server.
- API review: `CompatibilityLevel` on `SqlServerDatabaseOptions`, `DatabaseOptions.Port` is `int?`,
  `UpdateRangeAsync` returns `int`, full-text terms are parameters, telemetry named `Zonit.Extensions.Databases`.
- Trimming annotations on `TContext`; the library's own code has no unannotated AOT warning.

## 11.0.0-preview.1 (2026-12-10)

- `net11.0` and EF Core 11 only.
- `ToListAsync` replaces `GetListAsync`/`SelectAsync` and never returns `null`.
- `DeleteAsync` always removes the row; `SoftDeleteAsync`/`SoftDeleteRangeAsync` for `ISoftDeletable`.
- Named soft-delete query filter; `WithDeleted()`/`OnlyDeleted()`.
- Split queries only for queries that load a collection; `AsSingleQuery()`/`AsSplitQuery()`.
- Value-object conventions in `ConfigureConventions`; stored values read through `FromStorage`.
- Per-context connections (`Database:Contexts:{Name}`); startup migrations in parallel across databases; meter,
  traces and log event ids.
- Edits write only changed columns and no longer attach the loaded graph.
- Includes 1.1.5: bulk operations honour ordering and paging; EF Core command logging is left to the app.
