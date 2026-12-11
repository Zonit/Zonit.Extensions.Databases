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

Precedence: context value, then configuration, then `ConfigureDatabaseMigrations`, then the default. Read at startup.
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

- Meter and ActivitySource `Zonit.Extensions.Databases`: `.AddMeter("Zonit.Extensions.Databases")`,
  `.AddSource("Zonit.Extensions.Databases")`.
- `zonit.databases.migration.duration` (histogram, s) with `zonit.db_context.name` and `zonit.migration.outcome`
  (`up_to_date`, `applied`, `failed`, `cancelled`); `zonit.databases.applied_migrations` (counter).
- Span `migrate {Context}` per context, a root span.
- Logs: category `Zonit.Extensions.Databases.Migrations.MigrationGate`, event ids 2101-2123 (2121 failed, 2122 app
  stops). Zonit.Extensions.Databases owns ids 2000-2999.
