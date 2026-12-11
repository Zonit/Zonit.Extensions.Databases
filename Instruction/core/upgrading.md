---
description: "Upgrading from 1.1.x and between the 11.0 previews: renamed and removed APIs with their replacements, and the behaviour changes to check in existing code."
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

Also changed, usually nothing to do:

- Edits (`UpdateAsync(id, action)`, soft deletes, `RestoreAsync`, `UpdateRangeAsync`) write only the columns that
  changed, so a concurrent change to another column is kept; `UpdateRangeAsync` counts only the rows it changed.
- A second soft delete keeps the first `DeletedAt` and returns `false`; so does a soft delete of a missing row (1.1.x
  threw `DbUpdateConcurrencyException`).
- `.Extension(...)` calls each provider once per read with the distinct ids (`InitializeManyAsync`), in one DI scope;
  a provider can implement `InitializeManyAsync` to load them in one request.
- Only queries that load a collection are split, the context's `UseQuerySplittingBehavior` wins, and a split read
  retries once, then throws `DbQueryConcurrencyException` (queries.md).
- Startup migrations of different databases run in parallel; those of one database still one at a time. A migration
  that uses a context of another database waits for it instead of failing.
- A number that is not a mode in `Database:Migrations:Mode` fails with `OptionsValidationException`.
- A missing `Database` section throws `DatabaseException` when the host starts (or at the first database use), not
  inside `AddDbSqlServer`; no second service provider is built.
- `Database:Contexts:{ContextTypeName}` can give one context its own connection settings.
- The connection string uses `Raw` and `Port`; an invalid keyword in `Parameters` fails at startup.
- Stored value objects always read back: `Currency`, `Title`, `Description` and `Url` read through `FromStorage`, so a
  value valid in 1.1.x reads and writes back unchanged; a converter of your own should call `FromStorage` too. A
  stored relative `Url` reads back as stored.
- `Percent`, `Slug` and `UserAgent` are mapped by convention (value-objects.md).
- EF Core command logs follow your logging configuration (the Release build no longer forces them to `Warning`).
- Microsoft.Data.SqlClient 7: Entra ID authentication needs `Microsoft.Data.SqlClient.Extensions.Azure`.
- A custom `IFilterableQuery<TEntity>` adds `AsSingleQuery`, `AsSplitQuery`, `WithDeleted` and `OnlyDeleted`; a
  custom repository implements `ISoftDeleteProvider<T>`/`ISoftDeleteRangeProvider<T>` for the soft-delete extensions.

EF Core 11 changes in your own code
([breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)):

- The `EFOptimizeContext` MSBuild property is removed: use `EFScaffoldModelStage` and `EFPrecompileQueriesStage`.
- Owned JSON collections without a key (`OwnsMany(..., b => b.ToJson())`) are obsolete: use
  `ComplexCollection(..., b => b.ToJson())` or give the owned type a key.
- New migrations get class names with the migration id, and the EF tools no longer bring in
  `Microsoft.EntityFrameworkCore.Design`: reference it in the project you run `dotnet ef` against.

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

| preview.3 | preview.4 |
|---|---|
| `IMappingService.MapList` returning `IReadOnlyList<TDto>?` | returns `IReadOnlyList<TDto>`, never `null`: change your implementation |
| `MigrationOptions` (per-context migration settings) | `ContextMigrationOptions` |
| `ServiceCollectionExtensions.AddDbSqlServer(...)` called statically | `SqlServerServiceCollectionExtensions` |
| `AddDbMigrationSqlServer<T>(...)` | `AddDbMigration<T>(...)` |
| `new DatabaseException(message, ...)` with more arguments | `new DatabaseException(message)` |
| `SqlServerRepository<T, TContext>(IDbContextFactory<TContext>)` (also PostgreSQL) | `(RepositoryContext<TContext>)` or `(IDbContextFactory<TContext>, IServiceProvider)` |
| `RepositoryContext<T>.CreateContext()` | `await CreateContextAsync()` |
| `AddDbOptionsSqlServer()`/`AddDbOptionsPostgreSql()`, `To*ConnectionString()` | internal: `AddDbSqlServer`/`AddDbContextSqlServer` (PostgreSQL alike) bind the section |
| `PassThroughMappingService`, `SoftDeleteBehavior`, `IncludeInfo.EntityType`/`PropertyType`, `DatabaseProvider.Name` | internal or removed; nothing replaces them |

Then check:

1. `RestoreAsync` is an extension (`SoftDeleteExtensions`): the same call compiles only for an `ISoftDeletable`
   entity, and a mock needs `ISoftDeleteProvider<T>` (Moq: `mock.As<ISoftDeleteProvider<Blog>>()`).
2. A project that used `Host`/`HostApplicationBuilder` only through this package references
   `Microsoft.Extensions.Hosting` itself (ASP.NET Core apps already have it).
3. `DeleteAsync` returns `false` for a missing row instead of throwing `DbUpdateConcurrencyException`.
4. `GetServices<IDatabaseExtension>()` no longer lists the providers of `AddDatabaseExtension`; resolve
   `IDatabaseExtension<T>`. Registered twice for one type, the last registration wins.
5. `SqlServerRepository<TEntity, TContext>` no longer derives from `SqlServerRepository<TEntity>`.
6. Code that finds `MigrationEvent<TContext>` by its full type name: it is
   ``Zonit.Extensions.Databases.Migrations.MigrationEvent`1``.
