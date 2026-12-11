---
description: "Startup migrations: Gated (default), Blocking and Background modes, per-context and global settings, contexts registered by hand (AddMigrationGate), the readiness health check, metrics, traces and log event ids."
---

# Startup migrations

`AddDbSqlServer`/`AddDbPostgreSql` apply pending EF Core migrations when the host starts. Do not also call
`Database.Migrate()`; to migrate another way, set `AutoMigrate = false`.

| `MigrationMode` | Startup | Database use while migrating | On failure |
|---|---|---|---|
| `Gated` (default) | does not wait | each use of that context waits for its own migration | uses throw `DatabaseMigrationException`; the app stops |
| `Blocking` | waits for all blocking contexts before hosted services start | not held | startup aborts |
| `Background` | does not wait | not held: old schema possible | the host stops |

Contexts of one database migrate one at a time in registration order; different databases migrate in parallel. A
migration must not use another context of the same database. Design-time tools (`dotnet ef`) never run them.

## Settings

```csharp
builder.Services.AddDbSqlServer<AppDbContext>(migration =>
{
    migration.Mode = MigrationMode.Blocking;   // this context only; unset = global
    migration.AutoMigrate = false;
});

builder.Services.ConfigureDatabaseMigrations(o => o.Mode = MigrationMode.Gated);  // global default
```

```json
{ "Database": { "Migrations": { "Mode": "Gated", "AutoMigrate": true } } }
```

The per-context delegate sets `ContextMigrationOptions`; `ConfigureDatabaseMigrations` sets the global
`DatabaseMigrationOptions` (section `Database:Migrations`). Precedence: context value, then configuration, then
`ConfigureDatabaseMigrations`, then the default. Read at startup.
An invalid value stops the host (`InvalidOperationException` naming the key, or `OptionsValidationException`).

## Context registered by hand

```csharp
services.AddDbContextFactory<MyContext>((sp, options) =>
{
    options.UseSqlServer(connectionString);
    options.AddMigrationGate<MyContext>(sp);    // without it Gated falls back to Blocking (log 2101)
});
services.AddDbMigration<MyContext>();           // or AddDbMigration<MyContext>(MigrationMode.Blocking)
```

## Health check

With `builder.Services.AddHealthChecks()`, the check `database-migrations` (tags `database`, `migrations`, `ready`) is
Unhealthy while a `Gated` migration runs or has failed. It has no `live` tag. Map it to readiness:

```csharp
app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });
```

## Telemetry

Meter and ActivitySource `Zonit.Extensions.Databases`, for every provider: `.AddMeter("Zonit.Extensions.Databases")`,
`.AddSource("Zonit.Extensions.Databases")`. The meter comes from the host's `IMeterFactory`.

| instrument | type | unit | attributes | measures |
|---|---|---|---|---|
| `zonit.databases.migration.duration` | histogram | `s` | `zonit.db_context.name`, `zonit.migration.outcome`, `error.type` when `failed` | one context's startup migration, from its start (host start or first database use) until done: the pending check, the wait for earlier migrations of the same database, and applying. In `Gated` mode, the longest a database use of the context waited. |
| `zonit.databases.applied_migrations` | counter | `{migration}` | `zonit.db_context.name` | EF Core migrations a start applied, per context |

- `zonit.db_context.name` is the DbContext type's full name; `error.type` the exception type's full name.
- `zonit.migration.outcome`: `up_to_date` (nothing pending), `applied`, `failed`, `cancelled` (the host stopped first;
  not an error). Bucket boundaries advised from 5 ms to 10 minutes.
- Span `migrate {Context}` (short type name) per context, internal and a root span (the migration belongs to the app,
  not to the request that may have started it); EF Core's and SqlClient's spans nest under it. On failure: status
  `Error`, `error.type`, and the exception as an event.
- Nobody listening, nothing measured or allocated; the gate's open fast path has no telemetry.

Logs: source-generated, category `Zonit.Extensions.Databases.Migrations.MigrationGate`, no connection strings.
Zonit.Extensions.Databases owns event ids 2000-2999.

| id | level | when |
|---|---|---|
| 2101 | Warning | a `Gated` context's options lack the gate (`AddMigrationGate`): its migrations block startup instead |
| 2111 | Information | a context is about to apply its pending migrations (their count) |
| 2112 | Information | the same, when the pending migrations could not be read |
| 2113 | Information | a context's migrations were applied |
| 2114 | Debug | a context had nothing pending |
| 2121 | Error | a context's migration failed (the exception) |
| 2122 | Critical | `Gated`: the application stops because of that failure |
| 2123 | Debug | reading the pending migrations failed (the exception); the context migrates in its turn anyway |
