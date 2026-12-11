---
description: "Upgrading from 1.1.x, and from an 11.0 preview to preview.4: renamed and removed APIs with their replacements, the compiler error each one gives, search and replace commands, and the behaviour changes to check in existing code."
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

## From 11.0.0-preview.1 to preview.4

Also from preview.2 or preview.3: a step that does not apply finds nothing. Run the commands in Git Bash at the
repository root. `sed -b` keeps CRLF line endings.

1. Set every `Zonit.Extensions.Databases*` package to `11.0.0-preview.4`:

   ```bash
   git grep -lE 'Include="Zonit\.Extensions\.Databases[^"]*"' -- '*.props' '*.csproj' \
     | xargs sed -b -i -E 's/(Include="Zonit\.Extensions\.Databases[^"]*"[^>]*Version=")11\.0\.0-preview\.[123]"/\111.0.0-preview.4"/'
   ```

2. Apply C1 below (it is mechanical and covers almost every error), then build.
3. Fix each remaining error with the row whose code and member name match the message. Change only the lines the
   compiler reports.
4. Open every call site the searches in the second table find. That code compiles unchanged but behaves differently.
5. Build with no errors and no new warnings, then run the tests.

### Compile errors

| # | Old | New | Error |
|---|---|---|---|
| C1 | `GetAsync()`, `GetFirstAsync()`, `GetAsync<TDto>()`, `GetFirstAsync<TDto>()` | `FirstOrDefaultAsync()`, `FirstOrDefaultAsync<TDto>()` | CS0619 |
| C2 | `IReadOnlyList<TDto>? MapList<TDto>(IEnumerable<object>? entities)` in your `IMappingService` | `IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities)`, returning `[]` instead of `null` | CS8766 (a warning; an error with warnings as errors) |
| C3 | `BindConfiguration(...)`, `Configure<T>(configuration)`, `Host`, `HostApplicationBuilder` in a project that had them only through this package | reference `Microsoft.Extensions.Options.ConfigurationExtensions` (options) or `Microsoft.Extensions.Hosting` (host) yourself | CS1061, CS0246, CS0103 |
| C4 | `MigrationOptions` | `ContextMigrationOptions` | CS0246 |
| C5 | `AddDbMigrationSqlServer<T>(...)` | `AddDbMigration<T>(...)` | CS1061 |
| C6 | `new DatabaseException(message, ...)` with more than one argument | `new DatabaseException(message)` | CS1729 |
| C7 | `: SqlServerRepository<T, TContext>(factory)` with only an `IDbContextFactory<TContext>` (PostgreSQL alike) | take `RepositoryContext<TContext> context` and pass `(context)`, or pass `(factory, serviceProvider)` | CS1503 |
| C8 | `repositoryContext.CreateContext()` | `await repositoryContext.CreateContextAsync()` | CS1061 |
| C9 | `AddDbOptionsSqlServer()`, `AddDbOptionsPostgreSql()`, `ToSqlServerConnectionString()`, `ToPostgreSqlConnectionString()` | delete: `AddDbSqlServer`/`AddDbContextSqlServer` (PostgreSQL alike) bind the `Database` section | CS1061 |
| C10 | `PassThroughMappingService`, `SoftDeleteBehavior` | delete: without an `IMappingService` registration the repository passes entities through | CS0122 |
| C11 | `ServiceCollectionExtensions.AddDbSqlServer(...)`, `ServiceCollectionExtensions.AddDatabaseExtension(...)` called as static methods | `SqlServerServiceCollectionExtensions.AddDbSqlServer(...)`, `DatabaseServiceCollectionExtensions.AddDatabaseExtension(...)`, or the extension call | CS0103 |
| C12 | `int port = options.Port` | `Port` is `int?`; `null` means the provider's default port | CS0266 |
| C13 | `DatabaseOptions.CompatibilityLevel` in code | `SqlServerDatabaseOptions.CompatibilityLevel` (the configuration key is unchanged) | CS1061 |
| C14 | `await query.UpdateRangeAsync(...) ?? 0` | `UpdateRangeAsync` returns `int`: drop `?? 0` | CS0019 |
| C15 | `RestoreAsync(id)` on an entity that is not `ISoftDeletable` | soft delete needs `ISoftDeletable`; remove the call | CS0311 |
| C16 | `using Zonit.Extensions.Databases.PostgreSql.Extensions;` | delete the line: `SetPrefix` and the other model methods are in `Microsoft.EntityFrameworkCore` | CS0234 |
| C17 | `IncludeInfo.EntityType`, `IncludeInfo.PropertyType`, `DatabaseProvider.Name` | removed; nothing replaces them | CS1061 |
| C18 | the protected `SqlServerRepository<TEntity>(IDbContextFactory<DbContext>, IServiceProvider, bool)` constructor | derive from `SqlServerRepository<TEntity, TContext>` | CS1729 |

C1, every file at once. It renames calls with no argument or only a cancellation token; other libraries'
`GetAsync(url)` and `GetAsync(key, token)` take more and do not match:

```bash
git grep -lE '\.Get(First)?Async(<[^>]+>)?\([[:space:]]*([A-Za-z_]*[Tt]oken|ct|CancellationToken\.None|default)?[[:space:]]*\)' -- '*.cs' \
  | xargs sed -b -i -E 's/\.Get(First)?Async(<[^>]+>)?\(([[:space:]]*([A-Za-z_]*[Tt]oken|ct|CancellationToken\.None|default)?[[:space:]]*)\)/.FirstOrDefaultAsync\2(\3)/g'
```

After C1, an error that names `FirstOrDefaultAsync` with CS1929, CS0411 or CS1061 is a call to a `GetAsync()` of your
own type (a service or a repository interface of your own), not of this package: restore that one call to `GetAsync`.
A CS0619 that is left is a call with other arguments (named, or split over lines): rename it by hand.

Searches for C2-C18 (`git grep -nE '<pattern>' -- '*.cs'`):

| # | Pattern |
|---|---|
| C2 | `MapList<` |
| C3 | `BindConfiguration\(`, `Host\.Create`, `HostApplicationBuilder` |
| C4 | `\bMigrationOptions\b` (use `git grep -nw MigrationOptions`) |
| C5 | `AddDbMigrationSqlServer` |
| C6 | `new DatabaseException\(` |
| C7 | `(SqlServer\|PostgreSql)Repository<[^>]+,[^>]+>\(` |
| C8 | `\.CreateContext\(\)` |
| C9 | `AddDbOptions(SqlServer\|PostgreSql)`, `To(SqlServer\|PostgreSql)ConnectionString` |
| C10 | `PassThroughMappingService`, `SoftDeleteBehavior` |
| C11 | `ServiceCollectionExtensions\.(AddDb\|AddDatabase)` |
| C12 | `\.Port[^A-Za-z0-9_]` |
| C13 | `CompatibilityLevel` |
| C14 | `UpdateRangeAsync` |
| C15 | `RestoreAsync` |
| C16 | `Databases\.PostgreSql\.Extensions` |
| C17 | `IncludeInfo`, `DatabaseProvider\.Name` |
| C18 | `: SqlServerRepository<[^,>]+>\(` |

In the patterns above `\|` is the table's escape for `|`: type `|`.

### Compiles, behaves differently

Open every line the search finds (`git grep -nE '<pattern>' -- '*.cs'`) and check what the last column says.

| # | Change | Pattern | Check |
|---|---|---|---|
| B1 | `DeleteAsync(entity)`/`DeleteAsync(id)` return `false` for a row that does not exist instead of throwing `DbUpdateConcurrencyException` | `\.DeleteAsync\(`, `DbUpdateConcurrencyException` | code that catches the exception around a repository delete to detect a missing row: test the returned `bool` instead |
| B2 | `UpsertAsync(entity)` decides insert or update by the stored row (a soft-deleted one counts), writes owned types and inserts only the given row, not the graph it holds | `\.UpsertAsync\(` | a call that relied on Upsert inserting the related entities: add them through their own repository |
| B3 | `RestoreAsync` is an extension method (`SoftDeleteExtensions`) | `Setup\(.*RestoreAsync` | a Moq setup compiles but throws at run time: set it up on `mock.As<ISoftDeleteProvider<T>>()` |
| B4 | `GetServices<IDatabaseExtension>()` no longer lists the registered extensions | `GetServices<IDatabaseExtension>` | resolve `IDatabaseExtension<T>` |
| B5 | `AddDatabaseExtension<T, …>()` twice for one `T`: the last registration wins | `AddDatabaseExtension<` | two registrations for the same model type |
| B6 | `SqlServerRepository<TEntity, TContext>` no longer derives from `SqlServerRepository<TEntity>` | `(is\|as) (SqlServer\|PostgreSql)Repository<[^,>]+>[^,]` | a type test against the one-argument class is now `false` |
| B7 | Log categories, meters and activity sources are named `Zonit.Extensions.Databases…` (were `…SqlServer…`); `MigrationEvent` is in `Zonit.Extensions.Databases.Migrations` | `Zonit\.Extensions\.Databases\.SqlServer` (also in `*.json`) | logging filters and dashboards that name the old categories |
| B8 | `MapList` and `ToListAsync` never return `null` | `MapList<`, `ToListAsync` | nothing to fix; `?? []` after them is redundant |
| B9 | A stored `Culture` or `Color` that does not parse reads as `Culture.Empty`/`Color.Transparent` instead of failing the query | none | nothing to fix in code |
