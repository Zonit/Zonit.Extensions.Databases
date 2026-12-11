---
description: "Set-up: entity, DbContext on DatabaseContextBase, a repository over RepositoryContext, registration with AddDbSqlServer/AddDbPostgreSql and the Database configuration section."
globs: "**/*Repository.cs,**/*DbContext.cs,**/*DatabaseContext.cs"
---

# Set-up: entity, context, repository, registration

Packages: `Zonit.Extensions.Databases.SqlServer` or `Zonit.Extensions.Databases.PostgreSql` in the app (each brings
`Zonit.Extensions.Databases` and `.Abstractions` at its exact version); `.Abstractions` alone in a project that only
declares repository interfaces. 11.x targets `net11.0` and EF Core 11.

## Entity

```csharp
public class Blog
{
    public Guid Id { get; set; }                     // Guid or int key
    public Title Title { get; set; }                 // value objects map by convention (value-objects.md)
    public UserModel? User { get; set; }             // extension property: filled by IDatabaseExtension (extensions.md)
    public Guid? UserId { get; set; }
    public DateTime Created { get; private set; } = DateTime.UtcNow;
}
```

## Context

```csharp
using Zonit.Extensions.Databases.SqlServer;            // DatabaseContextBase, SqlServerRepository, RepositoryContext
using Zonit.Extensions.Databases.SqlServer.Extensions; // SetPrefix

internal sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DatabaseContextBase<AppDbContext>(options)
{
    public DbSet<Blog> Blogs { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.SetPrefix("App", "Cms");          // schema App, tables [App].[Cms.Blog]
        modelBuilder.Entity<Blog>().HasIndex(b => b.Created);
        base.OnModelCreating(modelBuilder);
    }
}
```

`DatabaseContextBase` adds three conventions; your own configuration wins over each:

| Convention | Opt out |
|---|---|
| Value-object converters and column types | configure the property yourself |
| Soft-delete query filter on `ISoftDeletable` entities (crud.md) | `protected override bool EnableSoftDeleteFilter => false;` |
| A class-typed `X` next to a `Guid XId` is an extension property, not mapped | `protected override bool AutoIgnoreExtensionProperties => false;` |

`X` + `XId` stays a real navigation when `X`'s type has a `DbSet`, is configured before `base.OnModelCreating`, or is
owned. On a plain `DbContext` call `configurationBuilder.UseZonitValueObjectConventions()` and
`configurationBuilder.UseZonitSoftDeleteFilter()` in `ConfigureConventions`.

## Repository

```csharp
public interface IBlogRepository : IDatabaseRepository<Blog>
{
    Task<IReadOnlyList<Blog>> GetRecentAsync(CancellationToken ct = default);
}

internal sealed class BlogRepository(RepositoryContext<AppDbContext> context)
    : SqlServerRepository<Blog, AppDbContext>(context), IBlogRepository
{
    public async Task<IReadOnlyList<Blog>> GetRecentAsync(CancellationToken ct = default)
    {
        await using var db = await CreateContextAsync(ct);   // a new AppDbContext; dispose it
        return await db.Blogs.AsNoTracking()
            .Where(b => b.Created > DateTime.UtcNow.AddDays(-7))
            .ToListAsync(ct);
    }
}
```

- The fluent API is on the repository itself: `repo.Where(...)`, `repo.OrderBy(...)`, `repo.ToListAsync()`. No
  `AsQuery()` needed except before full-text and `WithDeleted()`/`OnlyDeleted()` (queries.md).
- What the fluent API cannot express (joins, `GroupBy`, ranked full-text, raw SQL) is a repository method over
  `CreateContextAsync()`. Services inject the repository interface, never the context or its factory.
- Repository reads are no-tracking. Change rows with `UpdateAsync` (crud.md), not by editing a read object.

## Registration

```csharp
builder.Services.AddDbSqlServer<AppDbContext>();   // context factory, RepositoryContext<AppDbContext>, startup migration
builder.Services.AddTransient<IBlogRepository, BlogRepository>();
```

```json
{
  "Database": {
    "Server": "localhost",
    "Name": "App",
    "User": "app",
    "Password": "<secret>",
    "Parameters": "Encrypt=True;TrustServerCertificate=True"
  }
}
```

- `Raw` takes a whole connection string; the other connection keys are then ignored. `Port` left out = provider default.
- `Database:Contexts:{ContextTypeName}` overrides keys for one context (another database or server).
- Read once when the context options are built: a change needs a restart.
- Overload `AddDbSqlServer<T>(migration => ..., sql => ..., (services, options) => ...)`: migration settings
  (migrations.md), provider options, then the whole `DbContextOptionsBuilder`.

PostgreSQL: `PostgreSqlRepository<TEntity, TContext>`, `Zonit.Extensions.Databases.PostgreSql.DatabaseContextBase<T>`,
`AddDbPostgreSql<T>()`; same members (postgresql.md). `AddDbSqlServer`/`AddDbPostgreSql` are in namespace
`Zonit.Extensions`; `IDatabaseRepository<T>`, `Page<T>` and `ISoftDeletable` in `Zonit.Extensions.Databases`.
