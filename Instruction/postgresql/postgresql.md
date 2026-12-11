---
description: "PostgreSQL: AddDbPostgreSql, connection settings, the full-text configuration and its GIN index, and what behaves differently from SQL Server (case-sensitive strings, timestamptz, per-provider migrations)."
---

# PostgreSQL

```csharp
builder.Services.AddDbPostgreSql<AppDbContext>();
builder.Services.AddTransient<IBlogRepository, BlogRepository>();

internal sealed class BlogRepository(RepositoryContext<AppDbContext> context)
    : PostgreSqlRepository<Blog, AppDbContext>(context), IBlogRepository;

internal sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : Zonit.Extensions.Databases.PostgreSql.DatabaseContextBase<AppDbContext>(options);
```

Same repository members, queries, pages, migrations and health check as SQL Server. The second delegate configures
Npgsql (`npgsql => npgsql.EnableRetryOnFailure()`), the third the whole `DbContextOptionsBuilder`.
`AddDbContextPostgreSql<TContext>()` registers only the context factory (same connection settings, with the migration
gate), for a context used without the repositories and without a startup migration.

## Configuration (`PostgreSqlDatabaseOptions`, section `Database`)

```json
{
  "Database": {
    "Server": "localhost",
    "Name": "app",
    "User": "app",
    "Password": "<secret>",
    "Parameters": "SSL Mode=Require;Maximum Pool Size=50",
    "FullTextConfiguration": "english"
  }
}
```

`Server` is the host, `Port` defaults to 5432, `Parameters` takes Npgsql keywords. `Raw` and `Contexts:{Name}` work as
on SQL Server.

## Full-text search

`WhereFullText` = `to_tsvector(config, column) @@ websearch_to_tsquery(config, @term)` (web search syntax: words,
`"phrases"`, `or`, `-excluded`); `WhereFreeText` uses `plainto_tsquery` (every word must occur). `config` is
`FullTextConfiguration`, default `simple` (no stemming: `cat` does not find `cats`).

```csharp
using Zonit.Extensions.Databases.PostgreSql;

var hits   = await repo.AsQuery().WhereFullText(x => x.Body, "running cats").ToListAsync();
var polish = await repo.AsQuery().WhereFullText(x => x.Body, "biegnące koty", "polish").ToListAsync();

modelBuilder.Entity<Article>()                     // the configuration is a SQL literal, so this index is used
    .HasIndex(a => a.Body)
    .HasMethod("GIN")
    .IsTsVectorExpressionIndex("english");
```

Options built by hand: `options.UseZonitFullTextConfiguration("english")`. Ranking (`ts_rank`), weights and stored
`tsvector` columns are repository methods with Npgsql's functions.

## Differences from SQL Server

- String comparisons are case-sensitive: `x.Name == "ann"` does not find `Ann`, nor does `Contains`. Use
  `EF.Functions.ILike` in a repository method, a `citext` column or a case-insensitive collation.
- `DateTimeOffset` is `timestamp with time zone`: values read back in UTC; writing a non-zero offset throws.
- `IpAddress` is `varchar(45)`, not `inet`.
- Migrations hold provider SQL: one migrations assembly per provider
  (`npgsql => npgsql.MigrationsAssembly("App.Migrations.PostgreSql")`).
- Vector search: `pgvector` through `Pgvector.EntityFrameworkCore` and `CosineDistance`, in a repository method.
