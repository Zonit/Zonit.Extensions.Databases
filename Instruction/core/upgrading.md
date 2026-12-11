---
description: "Upgrading from 1.1.x and from 11.0.0-preview.1: renamed and removed APIs with their replacements, and the behaviour changes to check in existing code."
---

# Upgrading

11.x targets `net11.0` and EF Core 11 only. 1.1.x (net8-net10) code is the most common source of wrong suggestions:
do not write 1.1.x APIs.

## From 1.1.x

| 1.1.x | 11.x |
|---|---|
| `GetListAsync()` (returned `null` for no rows) | `ToListAsync()` (empty list) |
| `GetListAsync<TDto>()` | `ToListAsync<TDto>()` |
| `SelectAsync(x => ...)` | `ToListAsync(x => ...)` |
| `DeleteAsync(x)` on an `ISoftDeletable` entity (soft) | `SoftDeleteAsync(x)` |
| `DeleteAsync(x, forceDelete: true)` | `DeleteAsync(x)` |
| `UpdateRangeAsync(...)` returning `int?` | returns `int`, 0 when nothing changed |
| `modelBuilder.UseZonitValueObjects()` | nothing (`DatabaseContextBase`), or `configurationBuilder.UseZonitValueObjectConventions()` |
| `MigrationOptions.UseBackgroundMigration = true/false` | `Mode = MigrationMode.Background/Blocking` |
| `AddDbMigrationSqlServer<T>(bool)` | `AddDbMigration<T>(MigrationMode)` |
| `Context<TContext>`, `IContext<TContext>`, `ContextBase`, `RepositoryAttribute` | removed: use the repository |

Renamed methods are compile errors (CS0619) that name the replacement; removed types and the `forceDelete`
parameter simply do not compile. Then check:

1. Remove `?? []`, `?? new List<T>()`, `is null`/`!= null` on list results and on `UpdateRangeAsync` results.
2. Search `DeleteAsync(` on `ISoftDeletable` entities: it still compiles and now removes the row. Use
   `SoftDeleteAsync(` where the row must stay.
3. Soft-deleted rows are now hidden from reads and `GetByIdAsync`; add `WithDeleted()` where they are needed.
4. `UpdateAsync(entity)`/`DeleteAsync(entity)` no longer attach the loaded graph: save children through their own
   repository; a hard delete follows the database's delete rule.
5. `.Extension(...)` throws on a missing `IDatabaseExtension<T>` or `{Property}Id` instead of leaving `null`.
6. An `X` + `XId` pair whose `X` has a `DbSet` (or is configured) is now a real navigation: run
   `dotnet ef migrations has-pending-model-changes`; add the migration or `[NotMapped]`.
7. Your `HasMaxLength`/`HasPrecision` on a value-object property now applies: the next migration may change columns.
8. SQL Server 2019 or a lower compatibility level: set `Database:CompatibilityLevel` (sqlserver.md).
9. Bulk operations honour `OrderBy`/`Skip`/`Take` (1.1.4 and earlier ignored them).
10. From 1.1.3 or earlier: startup migrations are `Gated` by default, not background; set
    `Mode = MigrationMode.Background` to keep the old behaviour. Code that finds the library's `MigrationEvent<TContext>`
    hosted services by type name, to migrate before startup, finds them only in `Background` mode; in `Gated` mode the
    gate keeps the app off the old schema instead.

## From 11.0.0-preview.1

- `CompatibilityLevel` moved to `SqlServerDatabaseOptions` (same configuration key). `DatabaseOptions.Port` is `int?`.
- Telemetry and log names: `Zonit.Extensions.Databases` and `Zonit.Extensions.Databases.Migrations.MigrationGate`
  (were `...SqlServer...`).
- `ServiceCollectionExtensions.AddDatabaseExtension(...)` called statically: the class is now
  `DatabaseServiceCollectionExtensions` (namespace `Zonit.Extensions` unchanged).
- `SqlServerRepository<TEntity>` lost its protected `(IDbContextFactory<DbContext>, IServiceProvider, bool)`
  constructor: derive from `SqlServerRepository<TEntity, TContext>`.
- `UpdateRangeAsync` returns `int`.
- New: `ToPageAsync`/`ToLastPageAsync`, `.Extension(navigation, property)`, the `Testing` package, PostgreSQL.
- Generic code passing its own `TContext` to `RepositoryContext<TContext>`/`AddDbMigration<TContext>` needs
  `[DynamicallyAccessedMembers]` on it (IL2091 otherwise).

## From 11.0.0-preview.2

No API change. The packages ship these AI-assistant docs.

## From 11.0.0-preview.3

No API change. New guide: entities.md.
