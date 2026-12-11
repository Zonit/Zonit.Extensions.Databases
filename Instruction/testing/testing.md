---
description: "Repository tests with TestDatabase<TContext>: the app's own registration on SQLite in memory by default, or on a real SQL Server or PostgreSQL when a connection string is set."
globs: "**/*Tests.cs"
---

# Testing repositories

Package `Zonit.Extensions.Databases.Testing`. Test the real context, registration and repositories; do not mock
`IDatabaseRepository<T>` to test a repository.

```csharp
using Zonit.Extensions.Databases.Testing;

[Fact]
public async Task Add_StoresTheBlog()
{
    await using var database = await TestDatabase<AppDbContext>.CreateAsync(services =>
    {
        services.AddDbSqlServer<AppDbContext>();                 // as the app registers it
        services.AddScoped<IBlogRepository, BlogRepository>();
    });

    var blogs = database.GetRequiredService<IBlogRepository>();
    await blogs.AddAsync(new Blog { Title = new Title("Hello") });

    await using var context = await database.CreateContextAsync();
    Assert.Equal(1, await context.Blogs.CountAsync());
}
```

- Each `TestDatabase` starts empty with the model's tables and deletes its database on dispose (`await using`).
- Your registration is kept; only the context's provider and connection are replaced. A context you do not register
  is registered with `AddDbContextFactory`.
- `Services` is one scope for the database's lifetime. Hosted services (startup migrations) are not started.
- `ConnectionString` and `IsInMemory` describe the database in use.

## SQLite or a real server

SQLite in memory (default) is fast and needs nothing installed. Use a server for full-text search, provider SQL in the
model (default value SQL, computed columns) or provider column behaviour:

```csharp
await using var database = await TestDatabase<AppDbContext>.CreateAsync(
    AppServices,
    options => options
        .UseServer(Environment.GetEnvironmentVariable("TEST_SQLSERVER"),
            (builder, connectionString) => builder.UseSqlServer(connectionString))
        .ConfigureContext(builder => builder.EnableSensitiveDataLogging()));
```

- With a connection string the helper creates a uniquely named database, builds tables with `EnsureCreated` (not your
  migrations) and drops it at the end; the database named in the string is never touched.
- A `null`/empty connection string stays on SQLite, so the same test runs everywhere.
- PostgreSQL: `builder.UseNpgsql(connectionString)`, plus `.UseZonitFullTextConfiguration("english")` when the app
  sets a full-text configuration.
