---
description: "SQL Server: AddDbSqlServer, connection settings and per-context connections, CompatibilityLevel, provider options, full-text indexes in the model, Entra ID authentication."
---

# SQL Server

```csharp
builder.Services.AddDbSqlServer<AppDbContext>();

builder.Services.AddDbSqlServer<MarketDbContext>(
    migration => { },                                             // migrations.md
    sql => sql.EnableRetryOnFailure().CommandTimeout(60),        // SqlServerDbContextOptionsBuilder
    (services, options) => options.AddInterceptors(services.GetRequiredService<AuditInterceptor>()));
```

Repository: `SqlServerRepository<TEntity, TContext>(RepositoryContext<TContext>)`; context:
`Zonit.Extensions.Databases.SqlServer.DatabaseContextBase<TContext>`. `AddDbContextSqlServer<TContext>()` registers
only the context factory (same connection settings, with the migration gate), for a context used without the
repositories and without a startup migration.

## Configuration (`SqlServerDatabaseOptions`, section `Database`)

```json
{
  "Database": {
    "Server": "localhost",
    "Port": 1433,
    "Name": "App",
    "User": "app",
    "Password": "<secret>",
    "Parameters": "Encrypt=True;TrustServerCertificate=True",
    "CompatibilityLevel": 150,
    "Contexts": {
      "MarketDbContext": { "Name": "Market" },
      "ArchiveDbContext": { "Raw": "Server=archive;Database=Archive;Integrated Security=True" }
    }
  }
}
```

- Built with `SqlConnectionStringBuilder`: passwords with `;` or quotes work. `Parameters` is applied last; an
  unknown keyword fails at startup. `Raw` replaces everything else.
- `Contexts:{ContextTypeName}` overrides the shared keys for that context. If the shared section uses `Raw`, a context
  section must set its own `Raw`.
- `CompatibilityLevel`: EF Core 11 emits SQL Server 2022 SQL (level 160). Set `150` for SQL Server 2019 or a database
  kept lower.
- Configure in code with `services.Configure<SqlServerDatabaseOptions>(...)`, not `DatabaseOptions`.
- No `Database` section: `DatabaseException` at host start or first use.

## Full-text index

`WhereFullText` (`CONTAINS`) and `WhereFreeText` (`FREETEXT`) need a full-text index. Declare it in the model; the
migration creates it:

```csharp
modelBuilder.HasFullTextCatalog("ftCatalog").IsDefault(true);
modelBuilder.Entity<Blog>()
    .HasFullTextIndex(b => new { b.Title, b.Content })
    .UseKeyIndex("PK_Blogs")              // unique, single-column, non-nullable: usually the primary key
    .UseLanguage("Content", "English");
```

Ranked results: `context.Blogs.FreeTextTable<Blog, Guid>("term", topN: 20)` joined back on the key, in a repository
method.

## Notes

- Entra ID (`Authentication=Active Directory Default`, `Managed Identity`, ...): add the
  `Microsoft.Data.SqlClient.Extensions.Azure` package (Microsoft.Data.SqlClient 7). `Active Directory Password` is
  obsolete.
- EF Core logs each command at `Information` in `Microsoft.EntityFrameworkCore.Database.Command`; raise that category
  to `Warning` in `Logging:LogLevel` for quiet logs.
- Vector search (SQL Server 2025 / Azure SQL): a `vector(n)` column and `EF.Functions.VectorDistance` in a repository
  method; embeddings from Zonit.Extensions.Ai.
