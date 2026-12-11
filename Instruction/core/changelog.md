---
description: "Release notes of the 11.0 line: what each preview added or changed. Read with upgrading.md to tell whether an API is new, renamed or gone."
---

# Changelog

## 11.0.0-preview.4

- New guide `entities.md`: entities in our style (naming, the value object per column, a provider-generated `Guid`
  key, UTC `…At` times, a status enum instead of deleting rows) and which indexes to add or leave to EF Core.
- The core guides also apply to `*DatabaseContext.cs` files, not only `*DbContext.cs`.
- No API change.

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
