# Zonit.Extensions.Databases

Zonit.Extensions.Databases is a flexible library for building repositories and handling CRUD operations on databases.  
It provides abstractions and interfaces, making it easy to manage database access and to extend your repositories with custom logic, REST API data, or other external sources.  
You can use your own repositories and expand them anytime with additional functions, while still keeping your codebase clean and modular.

## :package: NuGet Packages

### Abstraction
```
Install-Package Zonit.Extensions.Databases.Abstractions 
```
![NuGet Version](https://img.shields.io/nuget/v/Zonit.Extensions.Databases.Abstractions.svg)
![NuGet](https://img.shields.io/nuget/dt/Zonit.Extensions.Databases.Abstractions.svg)

### SQL Server Implementation
```
Install-Package Zonit.Extensions.Databases.SqlServer
```
![NuGet Version](https://img.shields.io/nuget/v/Zonit.Extensions.Databases.SqlServer.svg)
![NuGet](https://img.shields.io/nuget/dt/Zonit.Extensions.Databases.SqlServer.svg)

### PostgreSQL Implementation
```
Install-Package Zonit.Extensions.Databases.PostgreSql
```
![NuGet Version](https://img.shields.io/nuget/v/Zonit.Extensions.Databases.PostgreSql.svg)
![NuGet](https://img.shields.io/nuget/dt/Zonit.Extensions.Databases.PostgreSql.svg)

### Testing Helper
```
Install-Package Zonit.Extensions.Databases.Testing
```
![NuGet Version](https://img.shields.io/nuget/v/Zonit.Extensions.Databases.Testing.svg)
![NuGet](https://img.shields.io/nuget/dt/Zonit.Extensions.Databases.Testing.svg)

For test projects: see [Testing Your Repositories](#test_tube-testing-your-repositories).

Both providers bring in `Zonit.Extensions.Databases`, the EF Core code they share (query builder, repository, startup
migrations, conventions), at exactly their own version. Everything in this Readme works on both unless a section names
one provider; the SQL Server names (`SqlServerRepository`, `AddDbSqlServer`) have PostgreSQL twins
(`PostgreSqlRepository`, `AddDbPostgreSql`) with the same members. See [PostgreSQL](#elephant-postgresql) for what differs.

### Versions

The package major tracks .NET and EF Core:

| Package line | Target | EF Core | Zonit.Extensions |
|---|---|---|---|
| 11.x | `net11.0` | 11 | 11.x |
| 1.1.x | `net8.0`, `net9.0`, `net10.0` | 8 / 9 / 10 | 0.2.x (`net10.0` from 1.1.4: 10.0 preview) |


## :rocket: Features

- **Simplified Repository** - Single dependency constructor with `RepositoryContext<TContext>`
- **Fluent Query API** - `Where`, `Include`, `ThenInclude`, `OrderBy`, `Skip`, `Take` and more
- **Pages** - `ToPageAsync(number, size)` / `ToLastPageAsync(size)` return the rows and the counts (`Page<T>`)
- **Direct API on Repository** - No `AsQuery()` needed, just `repo.Where(...).ToListAsync()`
- **Table Naming Convention** - `SetPrefix("Schema", "Prefix")` for automatic table configuration
- **Extension Properties Convention** - Automatic in `DatabaseContextBase` (no manual call needed)
- **Protected Context Access** - `CreateContextAsync()` and `ContextFactory` for custom queries
- **Explicit Soft Delete** - `DeleteAsync()` / `DeleteRangeAsync()` remove rows; `SoftDeleteAsync()` / `SoftDeleteRangeAsync()` mark `ISoftDeletable` rows deleted and do not compile for other entities
- **Soft-Delete Query Filter** - Soft-deleted rows are hidden by a named EF Core query filter; `WithDeleted()` / `OnlyDeleted()` per query
- **Split Queries When Needed** - Queries that load collections are split; `AsSingleQuery()` / `AsSplitQuery()` per query
- **Value Objects Support** - Automatic EF Core converters for `Title`, `Price`, `Culture`, etc.
- **Extension Properties** - Load data from other services with one batched call per page, on the rows and on included related entities
- **SQL Server and PostgreSQL** - The same repositories, queries and migrations on both providers
- **Testing Helper** - Run your own context and repositories on SQLite in memory or a real server
- **AI Assistant Instructions** - Guides for Claude, Cursor and Copilot installed into your repository at build time


## :star2: Quick Start

### 1. Create a Repository

```csharp
// Single RepositoryContext<TContext> contains everything you need
internal class BlogRepository(RepositoryContext<DatabaseContext> context)
    : SqlServerRepository<Blog, DatabaseContext>(context), IBlogRepository
{
    // Custom method with direct database access
    public async Task<Blog?> GetRecentAsync()
    {
        // Protected method for direct DbContext access
        await using var context = await CreateContextAsync();
        
        return await context.Blogs
            .Where(b => b.Created > DateTime.UtcNow.AddDays(-7))
            .FirstOrDefaultAsync();
    }
}
```

### 2. Entity Model (No [NotMapped] needed!)

```csharp
public class Blog
{
    public Guid Id { get; set; }

    // No [NotMapped] attribute needed - use IgnoreExtensionProperties() in OnModelCreating
    public UserModel? User { get; set; }
    public Guid? UserId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public DateTime Created { get; private set; } = DateTime.UtcNow;
}
```

`IgnoreExtensionProperties()` (on by default in `DatabaseContextBase`) ignores a class-typed property `X` next to an
`XId` property when the application does not map `X`'s type itself. `X` + `XId` is also EF Core's pattern for a
navigation and its foreign key (`Post.Blog` + `Post.BlogId`), so the property is kept when its type:

- has a `DbSet` on the context,
- is configured with `modelBuilder.Entity<T>()` or an `IEntityTypeConfiguration<T>` before `base.OnModelCreating(modelBuilder)`,
- or is an owned type (`[Owned]`, `modelBuilder.Owned<T>()`, or `OwnsOne`/`OwnsMany` before the base call).

A type EF Core only found through the property itself, such as `UserModel` above, is an extension model and the
property is ignored. To keep another navigation, configure it with `HasOne` after the base call; to ignore a property
these rules keep, use `[NotMapped]` or `Ignore`.

Up to 1.1.4 every such pair was ignored, real navigations included (no foreign key, navigation never loaded). On
upgrade such a navigation becomes a relationship: a foreign key on `XId` and an index, so EF Core reports pending
model changes (`dotnet ef migrations has-pending-model-changes`) and EF Core 9+ refuses to migrate until there is a
migration for it. Either add that migration (the foreign key cannot be created while an `XId` points at a missing
row; existing rows are not changed), or keep the old mapping with `[NotMapped]` on the navigation or
`modelBuilder.Entity<Post>().Ignore(p => p.Blog)`.

How we model entities (naming, the value object for each column, keys, times, statuses) and which indexes to add or
leave to EF Core: [`Instruction/core/entities.md`](Instruction/core/entities.md).

### 3. Configure the DbContext

```csharp
internal class DatabaseContext(DbContextOptions<DatabaseContext> options) 
    : DatabaseContextBase<DatabaseContext>(options)
{
    public DbSet<Blog> Blogs { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Table naming: creates tables [Zonit].[Examples.Blog], [Zonit].[Examples.User]
        modelBuilder.SetPrefix("Zonit", "Examples");

        // Call base to auto-ignore extension properties (configurable via AutoIgnoreExtensionProperties).
        // Value object converters and the soft-delete query filter are conventions (ConfigureConventions),
        // so anything you configure yourself wins over them.
        base.OnModelCreating(modelBuilder);
    }
    
    // Optional: Disable auto-ignoring extension properties
    // protected override bool AutoIgnoreExtensionProperties => false;

    // Optional: Return soft-deleted rows from every query (no soft-delete query filter)
    // protected override bool EnableSoftDeleteFilter => false;
}
```


## :book: Fluent Query API

All query methods are available directly on the repository - no `AsQuery()` call needed!

### Filter with Where

```csharp
var blogs = await repo.Where(x => x.Title.Contains("C#")).ToListAsync();
var firstBlog = await repo.Where(x => x.Title == "Hello").GetFirstAsync();
```

### Eager Loading with Include / ThenInclude

```csharp
// Single navigation property (a relationship EF Core maps)
var post = await posts
    .Include(x => x.Blog)
    .Where(x => x.Id == postId)
    .GetAsync();

// ThenInclude for nested navigation
var post = await posts
    .Include(x => x.Blog)
        .ThenInclude(b => b.Category)
    .Where(x => x.Id == postId)
    .GetAsync();

// Collection includes - ThenInclude continues from each element, as in EF Core
var blog = await blogs
    .Include(x => x.Comments)
        .ThenInclude(c => c.Author)
    .GetAsync();

// Filtered collection include
var blog = await blogs
    .Include(x => x.Comments.Where(c => c.IsApproved))
    .GetAsync();
```

`Include` loads navigations from the database. An extension property such as `Blog.User` above is not one (the
context ignores it): load it with `.Extension(x => x.User)` (see [Extension Properties](#bulb-extension-properties)).

### Ordering

```csharp
var blogs = await repo
    .OrderByDescending(x => x.Created)
    .ThenBy(x => x.Title)
    .ToListAsync();
```

### Pages

`ToPageAsync` reads one page of an ordered query together with the total count; `ToLastPageAsync` reads the last
page without counting first:

```csharp
Page<Blog> page = await repo.Where(x => x.IsPublished).OrderBy(x => x.Created).ToPageAsync(pageNumber: 3, pageSize: 20);

page.Items        // the rows of page 3, never null
page.TotalCount   // rows in all pages
page.PageCount    // pages; 0 when there are no rows
page.HasPrevious  // page.Number > 1
page.HasNext      // page.Number < page.PageCount

var newest = await repo.OrderBy(x => x.Created).ToLastPageAsync(pageSize: 20);      // the newest rows
var titles = await repo.OrderBy(x => x.Created).ToPageAsync(x => x.Title, 1, 20);   // projected in SQL
var dtos = await repo.OrderBy(x => x.Created).ToPageAsync<BlogDto>(1, 20);          // mapped, as ToListAsync<TDto>
```

- **Only on an ordered query**: `ToPageAsync` exists after `OrderBy`/`OrderByDescending`, so a page without an order
  does not compile. The primary key is added as the last ordering, so rows with equal keys keep one order and no row
  appears on two pages.
- **Numbered from the start of the order**: page 1 holds the first rows, only the last page can be shorter. Ordered
  oldest first, page 1 holds the oldest rows and the last page the newest, so new rows only change the last page and
  add pages; existing page numbers keep their rows.
- **Two statements**: a `COUNT` and the page. A page past the end has no rows and the right counts, without the second
  statement. A page nearer the end than the start is read in the reverse order from the end, which skips fewer rows,
  so the last pages of a large table cost as little as the first.
- **Not one snapshot**: a row added or deleted between the two statements can move a row across a page boundary. When
  that matters, read the page in a repository method inside a transaction with snapshot isolation.
- `Where`, `Include`, `WithDeleted`/`OnlyDeleted`, the soft-delete filter and full-text conditions apply to both the
  count and the rows. A page number or size below 1 throws `ArgumentOutOfRangeException`.
- For infinite scroll over a very large table (keyset paging, `WHERE (Created, Id) > (@last, @lastId)`), write a
  repository method: it needs the last row of the previous page rather than a page number.

`Skip` and `Take` remain for other uses:

```csharp
var rows = await repo.OrderBy(x => x.Created).Skip(20).Take(10).ToListAsync();
```

`Take(0)` is valid and returns the same as a query that matches no rows (`ToListAsync` returns an empty list,
`CountAsync` returns `0`) without querying the database. A negative count throws `ArgumentOutOfRangeException`.

### Lists Are Never Null

`ToListAsync` returns an empty list, never `null`, when no rows match. It has three forms:

```csharp
IReadOnlyList<Blog> blogs = await repo.Where(x => x.IsPublished).ToListAsync();
IReadOnlyList<BlogDto> dtos = await repo.AsQuery().ToListAsync<BlogDto>();          // mapped to a DTO
var titles = await repo.OrderBy(x => x.Title).ToListAsync(x => new { x.Id, x.Title }); // projected in the database
```

They replace `GetListAsync`, `GetListAsync<TDto>` and `SelectAsync` of 1.1.x, which returned `null` for no rows (see
*Upgrading to 11.0* below).

### DTO Mapping

The `<TDto>` forms (`ToListAsync<TDto>`, `GetAsync<TDto>`, `GetFirstAsync<TDto>`, `ToPageAsync<TDto>`,
`ToLastPageAsync<TDto>`, `GetByIdAsync<TDto>`, `AddAsync<TDto>`) read the entities and then map them with the
`IMappingService` registered in DI, resolved once per repository. Without one, `TDto` must be the entity type or one
of its base types (the entity is returned as it is); any other `TDto` throws `InvalidOperationException`. Register
your mapper to map to DTOs:

```csharp
builder.Services.AddSingleton<IMappingService, MyMappingService>();

public sealed class MyMappingService : IMappingService
{
    public TDto? Map<TDto>(object? entity) => /* your mapper */;
    public IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities) => entities.Select(e => Map<TDto>(e)!).ToList();
}
```

`MapList` returns a list, never `null` (an empty one for no rows). Mapping runs in memory after the whole entity is
read; to read only a few columns, project in the database instead (`ToListAsync(x => new BlogDto(x.Id, x.Title))`),
which needs no mapping service.

### Count and Exists

```csharp
var count = await repo.CountAsync();
var exists = await repo.Where(x => x.Title == "Test").AnyAsync();
```

### Single and Split Queries

A query that loads a collection (an `Include` of a collection at any depth, or a collection in a `Select`) runs as a
[split query](https://learn.microsoft.com/en-us/ef/core/querying/single-split-queries): one SQL statement for the blogs
and one per collection, instead of JOINs that repeat every blog column for each comment. Other queries are a single
statement either way. If your context sets `UseQuerySplittingBehavior(...)`, that setting is used instead.

Choose per query:

```csharp
// One statement with JOINs: a consistent snapshot
var blog = await repo.Include(x => x.Comments).AsSingleQuery().GetFirstAsync();

// Split even when the context defaults to single queries
var blogs = await repo.Include(x => x.Comments).AsSplitQuery().ToListAsync();
```

Since EF Core 11 a split query throws `DbQueryConcurrencyException` when the rows change between its statements so
that they can no longer be matched (EF Core 10 silently returned empty collections). The read methods (`GetAsync`,
`GetFirstAsync`, `ToListAsync`, `AnyAsync`, `CountAsync`) then run the query once more on a new
context, as the [EF Core documentation](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)
recommends, and throw if it fails again. For a query that keeps failing on frequently changing data, use
`AsSingleQuery()`.

### Full-Text Search

`WhereFullText` and `WhereFreeText` filter by the database's full-text search. The term is sent as a parameter.

#### On SQL Server

`WhereFullText` (`CONTAINS`) and `WhereFreeText` (`FREETEXT`) filter by a full-text index:

```csharp
var blogs = await repo.AsQuery().WhereFreeText(x => x.Content, "database tuning").ToListAsync();
var exact = await repo.AsQuery().WhereFullText(x => x.Title, "\"query store\"").ToListAsync();
```

Since EF Core 11 the full-text catalog and index are part of the model, so migrations create them (no raw SQL in a
migration):

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.HasFullTextCatalog("ftCatalog").IsDefault(true);

    modelBuilder.Entity<Blog>()
        .HasFullTextIndex(b => new { b.Title, b.Content })
        .UseKeyIndex("PK_Blogs") // required: a unique, single-column, non-nullable index, usually the primary key
        .UseLanguage("Content", "English");

    base.OnModelCreating(modelBuilder);
}
```

For results ranked by relevance, use EF Core's `FreeTextTable` / `ContainsTable` in a repository method. They return the
key and rank of each match:

```csharp
await using var context = await CreateContextAsync();
var ranked = await context.Blogs
    .FreeTextTable<Blog, Guid>("database tuning", topN: 20)
    .Join(context.Blogs, r => r.Key, b => b.Id, (r, b) => new { Blog = b, r.Rank })
    .OrderByDescending(x => x.Rank)
    .ToListAsync();
```

See [Full-text search](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/full-text-search) in the EF Core
documentation.

#### On PostgreSQL

`WhereFullText` is `to_tsvector(config, column) @@ websearch_to_tsquery(config, @term)`: the term takes web search
syntax (words, `"quoted phrases"`, `or`, `-excluded`). `WhereFreeText` is the same with `plainto_tsquery`: every word of
the term must occur. No index is required, but without one every row is scanned.

The text search configuration (`config`) decides how words are normalized. It is `simple` by default (lower-cased, no
stemming, so `cat` does not find `cats`), set for the application or a context with `FullTextConfiguration`, and per
call as a third argument:

```json
{ "Database": { "FullTextConfiguration": "english" } }
```

```csharp
using Zonit.Extensions.Databases.PostgreSql;

var english = await repo.AsQuery().WhereFullText(x => x.Body, "running cats").ToListAsync();      // the context's config
var polish = await repo.AsQuery().WhereFullText(x => x.Body, "biegnące koty", "polish").ToListAsync(); // this call only
```

The configuration is written into the SQL as a literal, so a GIN index on the same expression is used:

```csharp
modelBuilder.Entity<Article>()
    .HasIndex(a => a.Body)
    .HasMethod("GIN")
    .IsTsVectorExpressionIndex("english");
```

For ranking (`ts_rank`), several columns with weights, or a stored `tsvector` column, write a repository method with
Npgsql's [full-text functions](https://www.npgsql.org/efcore/mapping/full-text-search.html). A context whose options
you build yourself sets its configuration with `options.UseZonitFullTextConfiguration("english")`.

#### Search by meaning

Full-text search matches words. To find rows by meaning ("cheap flights" finding "low-cost airfare"), store an
embedding of each row and order by vector distance. The library has no API for it: it depends on the model, the
column type and the index, so it belongs in a repository method.

- Compute the embedding with Zonit.Extensions.Ai (`IAiProvider.GenerateAsync(embeddingModel, text)` returns a
  `float[]`), when the row is written and for the search text.
- Store and query it with the provider's vector support: on SQL Server 2025 or Azure SQL, a `vector(n)` column
  (`SqlVector<float>`) ordered by `EF.Functions.VectorDistance("cosine", x.Embedding, query)`; on PostgreSQL, the
  `pgvector` extension through the `Pgvector.EntityFrameworkCore` package and its `CosineDistance`.
- Combine it with `Where` and the paging above in the same method, or blend it with full-text results.


## :gear: CRUD Operations

### Create

```csharp
var blog = await repo.AddAsync(new Blog
{
    Title = "Hello World",
    Content = "Example content"
});
```

### Read

```csharp
// By ID
var blog = await repo.GetByIdAsync(blogId);

// With DTO mapping
var blogDto = await repo.GetByIdAsync<BlogDto>(blogId);

// First with filter
var blog = await repo.Where(x => x.Title == "Hello").GetFirstAsync();

// All
var blogs = await repo.ToListAsync();
```

### Update

```csharp
// By ID with action
await repo.UpdateAsync(blogId, entity => entity.Title = "New Title");

// Or pass entity
blog.Title = "New Title";
await repo.UpdateAsync(blog);
```

- `UpdateAsync(id, action)` loads the row and writes only the columns the action changed, so a concurrent change to
  another column is kept. Prefer it for changing a few properties.
- `UpdateAsync(entity)` writes every column of that row, with the values the object has now, and its owned types (a new
  item of an owned collection is inserted). Entities it references, such as a loaded `Include`, are neither written nor
  attached: save them with their own repository.

### Delete

```csharp
// Removes the row, also of an ISoftDeletable entity
await repo.DeleteAsync(blogId);
// or
await repo.DeleteAsync(blog);

// Soft delete: sets DeletedAt and calls OnSoftDelete; compiles only for an ISoftDeletable entity
await repo.SoftDeleteAsync(blogId);
// or
await repo.SoftDeleteAsync(blog);
```

`DeleteAsync` always removes the row and its owned types; rows that reference it follow the database's delete rule
(cascade, set null, or an error for a restricted relationship), whether or not they were loaded with `Include`.
`SoftDeleteAsync` keeps the row and writes only `DeletedAt` and what `OnSoftDelete` changes. It exists only for
entities that implement `ISoftDeletable`: on any other entity the call does not compile.

### Bulk Update and Delete

`UpdateRangeAsync`, `DeleteRangeAsync` and `SoftDeleteRangeAsync` affect the rows the query selects, ordering and
paging included: the same rows `ToListAsync` returns.

```csharp
// Every matching row
await repo.Where(x => x.Created < cutoff).DeleteRangeAsync();

// Keep the 100 newest blogs, delete the rest
await repo.OrderByDescending(x => x.Created).Skip(100).DeleteRangeAsync();

// Soft-delete the matching rows instead (ISoftDeletable entities only)
await repo.Where(x => x.Created < cutoff).SoftDeleteRangeAsync();

// The 50 oldest drafts
await repo.Where(x => x.IsDraft).OrderBy(x => x.Created).Take(50).UpdateRangeAsync(x => x.IsArchived = true);
```

Paging without an ordering selects an arbitrary page, as in reads. Up to 1.1.4 `OrderBy`, `Skip` and `Take` were
ignored here and every row matching the filter was affected.

`UpdateRangeAsync` loads the selected rows, runs the action on each and saves through the change tracker: only the
columns the action changes are written, only for the rows it changes, and the result is the number of rows changed
(0 when none). `DeleteRangeAsync` runs one `DELETE` in the database without loading the rows, also for
`ISoftDeletable` entities. `SoftDeleteRangeAsync` loads the selected rows instead, sets `DeletedAt` and calls
`OnSoftDelete` on each that is not deleted yet, saves only when there is one, and returns how many it marked. It
selects as a read does, so a page is a page of the rows that are not deleted yet; `DeleteRangeAsync` bypasses the
soft-delete filter, so its page counts soft-deleted rows too (see the table below).

### Soft Delete with ISoftDeletable

Implement `ISoftDeletable` on entities that can be marked deleted instead of removed, and mark them with
`SoftDeleteAsync`:

```csharp
// Entity implements interface with optional custom logic
public class Blog : ISoftDeletable
{
    public Guid Id { get; set; }
    public string Title { get; set; }
    public string Status { get; set; } = "active";
    
    // Required by ISoftDeletable
    public DateTimeOffset? DeletedAt { get; set; }
    
    // Optional: Override to add custom logic when soft deleting
    public void OnSoftDelete()
    {
        Status = "deleted";
        // Add any additional cleanup logic here
    }
}

// Sets DeletedAt and calls OnSoftDelete()
await repo.SoftDeleteAsync(blogId);

// The same for every row the query selects
await repo.Where(x => x.Status == "spam").SoftDeleteRangeAsync();

// Removes the row, whatever the entity implements
await repo.DeleteAsync(blogId);

// Restore (clears DeletedAt)
await repo.RestoreAsync(blogId);
```

**Delete behavior:**
| Entity Type | `DeleteAsync` / `DeleteRangeAsync` | `SoftDeleteAsync` / `SoftDeleteRangeAsync` |
|-------------|------------------------------------|--------------------------------------------|
| Implements `ISoftDeletable` | Hard delete (removes from DB) | Soft delete (sets `DeletedAt`, calls `OnSoftDelete()`) |
| Does NOT implement `ISoftDeletable` | Hard delete | Does not compile (`CS0311`) |

`SoftDeleteAsync`, `SoftDeleteRangeAsync` and `RestoreAsync` are extension methods (`SoftDeleteExtensions`) on
`IDatabaseRepository<T>`, so they work on your own repository interface (`IBlogRepository : IDatabaseRepository<Blog>`);
`SoftDeleteRangeAsync` also works after `Where`, `Include`, `OrderBy`, `Skip` and `Take`. They call the provider
through `ISoftDeleteProvider<T>` and `ISoftDeleteRangeProvider<T>`, which the repositories of both providers implement;
on another implementation they throw `NotSupportedException`. A mock of your repository interface needs that interface
too (Moq: `mock.As<ISoftDeleteProvider<Blog>>()`). Up to 1.1.x `DeleteAsync` soft-deleted `ISoftDeletable` entities;
see *Upgrading to 11.0* below.

### Soft-Deleted Rows Are Hidden

A context deriving from `DatabaseContextBase` adds a named [query filter](https://learn.microsoft.com/en-us/ef/core/querying/filters),
`"SoftDelete"` (`SoftDeleteQueryFilter.Name`, `DeletedAt == null`), to every `ISoftDeletable` entity. Soft-deleted rows
disappear from every query on that context: the fluent API, `GetByIdAsync`, `UpdateAsync(id, ...)`, included
collections and your own EF Core queries.

```csharp
var active  = await repo.ToListAsync();                         // not deleted
var all     = await repo.AsQuery().WithDeleted().ToListAsync(); // deleted too
var deleted = await repo.AsQuery().OnlyDeleted().ToListAsync(); // deleted only

// Purge rows soft-deleted more than 30 days ago
var cutoff = DateTimeOffset.UtcNow.AddDays(-30);
await repo.AsQuery().OnlyDeleted().Where(x => x.DeletedAt < cutoff).DeleteRangeAsync();

// Your own EF Core query: bypass only this filter, keep your other named filters
await using var context = await CreateContextAsync();
var rows = await context.Blogs.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]).ToListAsync();
```

`WithDeleted()` and `OnlyDeleted()` bypass the filter for the whole query, so included collections contain
soft-deleted rows too. Your other query filters keep applying.

| Method | Soft-deleted rows |
|--------|-------------------|
| Reads (`ToListAsync`, `GetFirstAsync`, `CountAsync`, `AnyAsync`, `GetByIdAsync`), `UpdateAsync(id, ...)` | Hidden; the fluent reads take `WithDeleted()` / `OnlyDeleted()` |
| `UpdateRangeAsync` | Same as the fluent reads |
| `RestoreAsync` | Found and restored |
| `DeleteAsync(id)` | Found and removed |
| `SoftDeleteAsync(id)` | Found; returns `false` and keeps `DeletedAt` |
| `UpsertAsync` | Found and overwritten, `DeletedAt` included (a `null` one restores the row) |
| `DeleteRangeAsync` | Deleted with the other matching rows (a permanent delete; `Skip`/`Take` count them too); `OnlyDeleted()` limits it to them |
| `SoftDeleteRangeAsync` | Same as the fluent reads, paging included; already deleted rows keep their `DeletedAt` and are not counted |

The methods that find soft-deleted rows ignore only the `"SoftDelete"` filter: a tenant filter still applies, so
`RestoreAsync` cannot restore a row of another tenant.

- **Opt out** for a whole context with `protected override bool EnableSoftDeleteFilter => false;`. To change the
  filter for one entity, configure your own under the same name; it is kept instead of the library's:
  `modelBuilder.Entity<Blog>().HasQueryFilter(SoftDeleteQueryFilter.Name, b => true);`
- **Plain `DbContext`**: add the filter in `ConfigureConventions` with `configurationBuilder.UseZonitSoftDeleteFilter();`.
- **Unnamed filters**: EF Core cannot combine an unnamed filter (`HasQueryFilter(b => ...)`) with named ones, so an
  entity that has one gets no soft-delete filter. Add `b.DeletedAt == null` to it, or make it a named filter.
- **Inheritance**: EF Core puts filters on the root type only, so the root of a hierarchy must implement `ISoftDeletable`.
- **Required navigations**: querying comments with `Include(c => c.Blog)`, where `Blog` is a soft-deletable required
  principal, uses an inner join, so the comments of a soft-deleted blog drop out of the result. EF Core logs
  `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` for such relationships; make the navigation
  optional or give the dependent a matching filter.


## :bulb: Extension Properties

Load data from external sources (API, other services) into your entities:

### 1. Create Extension Handler

```csharp
public class UserExtension : IDatabaseExtension<UserModel>
{
    public async Task<UserModel?> InitializeAsync(Guid userId, CancellationToken ct = default)
    {
        // Fetch from external API, cache, or compute
        return new UserModel { Id = userId, Name = "Loaded from API" };
    }
}

// Registration
builder.Services.AddDatabaseExtension<UserModel, UserExtension>();
```

### 2. Use in Query

```csharp
var blog = await repo
    .Extension(x => x.User)  // Load User via extension
    .Where(x => x.Id == blogId)
    .GetAsync();

Console.WriteLine(blog.User?.Name); // "Loaded from API"
```

The entity needs the property (`User`, not mapped by EF Core) and a `Guid` or `Guid?` property named after it with
`Id` (`UserId`) that holds the id to load. A row whose property is already set, or whose id is `null` or
`Guid.Empty`, is left as it is.

### 3. Loading a Page at Once

A read loads every `.Extension(...)` once for all the rows it returned: one DI scope and one call to
`InitializeManyAsync` with the distinct ids, and rows with the same id share the loaded object. By default
`InitializeManyAsync` calls `InitializeAsync` for each distinct id in turn; implement it to load the page in one
request:

```csharp
public class UserExtension(IUserApi users) : IDatabaseExtension<UserModel>
{
    public Task<UserModel?> InitializeAsync(Guid id, CancellationToken ct = default)
        => users.GetAsync(id, ct);

    public async Task<IReadOnlyDictionary<Guid, UserModel>> InitializeManyAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var found = await users.GetManyAsync(ids, ct);
        return found.ToDictionary(u => u.Id);   // ids that are not found are left out
    }
}
```

### 4. Extensions of Related Entities

An extension property can sit on an entity the query includes. Name the navigation, then the property:

```csharp
var organization = await repo
    .Include(x => x.Teams).ThenInclude(t => t.Members)
    .Include(x => x.Field)
    .Extension(x => x.Field, f => f.Curator)                               // single navigation
    .Extension(x => x.Teams, t => t.Stats)                                 // every team
    .Extension(x => x.Teams.SelectMany(t => t.Members), m => m.Profile)    // every member of every team
    .Where(x => x.Id == organizationId)
    .GetFirstAsync();
```

- The navigation is a path of properties: `x => x.Field`, `x => x.Post.Blog`, `x => x.Teams`, `x => x.Team.Members`,
  `x => x.Teams.Select(t => t.Lead)` or `x => x.Teams.SelectMany(t => t.Members)`. It is read on the loaded rows,
  nothing is compiled.
- Every navigation on the path must be loaded by the query (`Include`, then `ThenInclude` for each further step,
  filtered includes too; owned and auto-included navigations always are). A path the query does not load fails the
  read and names the `Include` to add.
- The related entities of all rows are loaded like the rows themselves: one `InitializeManyAsync` call per
  `.Extension(...)` with the distinct ids, in one DI scope. Three extensions on three levels are three calls, however
  many rows and related entities the read returns. Pages (`ToPageAsync`) load them too.

### Errors

An extension that cannot load fails the read with `InvalidOperationException` instead of leaving the property `null`:
no `IDatabaseExtension<T>` registered for the property type (also when the read returns no rows), an expression
that does not select a property of the entity, no `Guid` `{Property}Id` next to the property, a navigation that is
not a path of properties, or one the query does not include.


## :package: Value Objects Support

Inherit from `DatabaseContextBase<T>` to automatically enable EF Core converters (on a plain `DbContext`, call
`configurationBuilder.UseZonitValueObjectConventions()` in `ConfigureConventions`):

| Value Object | Database Type | Max Length | Use Case |
|-------------|---------------|------------|----------|
| `Culture` | `NVARCHAR(10)` | 10 | Language codes (en-US, pl-PL); a longer one (`ca-ES-valencia`) fails on save, so configure `HasMaxLength(20)` for it |
| `Currency` | `NVARCHAR(10)` | 10 | Currency codes (USD, PLN) |
| `UrlSlug` | `NVARCHAR(200)` | 200 | SEO-friendly URLs |
| `Title` | `NVARCHAR(60)` | 60 | Page/content titles |
| `Description` | `NVARCHAR(160)` | 160 | Meta descriptions |
| `Content` | `NVARCHAR(MAX)` | - | Large text content |
| `Url` | `NVARCHAR(2048)` | 2048 | URLs with validation |
| `Price` | `DECIMAL(19,8)` | - | Product prices (non-negative) |
| `Money` | `DECIMAL(19,8)` | - | Balances, transactions (can be negative) |
| `Color` | `NVARCHAR(100)` | 100 | Colors in OKLCH format |
| `Asset` | `VARBINARY(MAX)` | - | Files with metadata |
| `FileSize` | `BIGINT` | - | Sizes in bytes |
| `Schedule` | `VARBINARY(20)` | 20 | Recurring schedules |
| `IpAddress` | `VARCHAR(45)` | 45 | IPv4 / IPv6 in canonical text form |
| `Country` | `CHAR(2)` | 2 | ISO 3166-1 alpha-2 codes (PL, DE) |
| `Percent` | `DECIMAL(18,4)` | - | Percentages in percent units (VAT, commission, change) |
| `Slug` | `VARCHAR(120)` | 120 | Validated keys and references (`brent-crude`) |
| `UserAgent` | `VARCHAR(512)` | 512 | Normalized `User-Agent` header |

Reads of `IpAddress`, `Country`, `Percent`, `Slug` and `UserAgent` never fail the query:

- `IpAddress`, `Country` and `Slug`: a stored value that does not parse, including a `CHAR(2)` column's padded empty value, reads as `Empty`. A `Slug` is never repaired: `"Gold"` reads as `Empty`, not as `"gold"`.
- `UserAgent` reads through `UserAgent.FromHeader`, so a raw header stored before the column held a `UserAgent` is normalized instead of rejected.
- `Percent` has no `Empty`: `default` is 0 %, and an absent value is `Percent?`, a `NULL` column kept apart from 0. A stored value with more than 4 decimals is rounded.

#### Overriding a convention, keeping an existing column

Explicit configuration of a value-object property wins over its convention, whether it is written before or after `base.OnModelCreating(modelBuilder)`. When you switch a property that already has a column to one of these types, keep the column as it is through explicit configuration. Do not let a migration convert it: altering the column rewrites every existing row (and `nvarchar` → `varchar` loses characters outside the column's code page).

```csharp
// Affiliations: Click.UserAgent stays nvarchar(max)
modelBuilder.Entity<Click>().Property(c => c.UserAgent).HasColumnType("nvarchar(max)");

// Identity: the session's UserAgent stays nvarchar(512)
modelBuilder.Entity<Session>().Property(s => s.UserAgent).IsUnicode();

// A percentage that is decimal(5,2) today
modelBuilder.Entity<Affiliate>().Property(a => a.Commission).HasPrecision(5, 2);
```

`dotnet ef migrations has-pending-model-changes` then reports no change for those columns.

`Url` reads absolute and relative URLs back as stored, with the rule `Url.TryCreate(value, allowRelative: true, ...)` applies; a stored value that does not parse reads as `Url.Empty` instead of failing the query. Up to 1.1.4 a relative URL, which `Url.TryCreate`, the implicit conversion from `string` and the JSON reader accept, failed the query on read.

```csharp
public class Article
{
    public Guid Id { get; set; }
    public Title Title { get; set; }           // Auto-converted, max 60 chars
    public Description Description { get; set; } // Auto-converted, max 160 chars
    public Price Price { get; set; }            // Auto-converted, decimal(19,8)
}
```

These are conventions, so your own configuration of a property wins, for example
`modelBuilder.Entity<Article>().Property(x => x.Title).HasMaxLength(100);`.


## :wrench: Service Registration

```csharp
// Register DbContext factory (connection from the "Database" configuration section),
// RepositoryContext<DatabaseContext> and startup migrations
builder.Services.AddDbSqlServer<DatabaseContext>();

// Register the repository: its one dependency, RepositoryContext<DatabaseContext>, comes from AddDbSqlServer
builder.Services.AddTransient<IBlogRepository, BlogRepository>();
```

### Connection Settings

`AddDbSqlServer` reads the `Database` configuration section (`SqlServerDatabaseOptions`: the connection settings of
`DatabaseOptions` and SQL Server's own `CompatibilityLevel`):

```json
{
  "Database": {
    "Server": "localhost",
    "Port": 1433,
    "Name": "MyApp",
    "User": "app",
    "Password": "<password>",
    "Parameters": "Encrypt=True;TrustServerCertificate=True",
    "CompatibilityLevel": 150
  }
}
```

- The connection string is built with `SqlConnectionStringBuilder`, so a password containing `;` or quotes works. A
  `Port` other than 1433 is added as `Server,Port`; leave it out for the default. The keywords in `Parameters` are applied last and override the
  values above; an unknown keyword fails at startup.
- `Raw` takes a complete connection string; the other connection settings are then ignored.
- `CompatibilityLevel`: EF Core 11 generates SQL for SQL Server 2022 (compatibility level 160) by default, for example
  `GREATEST`/`LEAST` for `Math.Max`/`Math.Min`. On SQL Server 2019, or a database kept at a lower level, set it (for
  example `150`). Leave it out to use EF Core's default.
- The settings are read once, when the DbContext options are built: a change needs a restart.
- To set them in code, configure `SqlServerDatabaseOptions` (`services.Configure<SqlServerDatabaseOptions>(...)`).
  `DatabaseOptions` is bound from the same section for code that reads the shared settings, but configuring it in code
  does not change the connection.

**One connection per context.** A context's own section, `Database:Contexts:{ContextTypeName}`, overrides the shared
settings key by key, so one plugin's context can use another database or server:

```json
{
  "Database": {
    "Server": "localhost",
    "Name": "MyApp",
    "User": "app",
    "Password": "<password>",
    "Contexts": {
      "MarketDbContext": { "Name": "Market" },
      "ArchiveDbContext": { "Raw": "Server=archive.local;Database=Archive;Integrated Security=True" }
    }
  }
}
```

`MarketDbContext` connects to `Market` on the same server with the same user; `ArchiveDbContext` uses its own connection
string; every other context uses `MyApp`. Contexts on different databases migrate in parallel, contexts on one database
one after another. If the shared section uses `Raw`, a context section must set its own `Raw`: a `Name` or `Server` there
would lose to the shared `Raw`, so it fails at startup instead.

Other SQL Server provider options go in a second delegate. It runs after the `Database` settings, so a
`UseCompatibilityLevel` there wins over `CompatibilityLevel`:

```csharp
builder.Services.AddDbSqlServer<DatabaseContext>(
    migration => { },  // migration options, see Migrations below
    sql => sql.EnableRetryOnFailure().CommandTimeout(60));
```

A third delegate gets the context's whole `DbContextOptionsBuilder` and runs last, for interceptors, logging or a
connection the configuration cannot express:

```csharp
builder.Services.AddDbSqlServer<MarketDbContext>(
    migration => { },
    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "market"),
    (services, options) => options.AddInterceptors(services.GetRequiredService<AuditInterceptor>()));
```

**Microsoft Entra ID**: EF Core 11 uses Microsoft.Data.SqlClient 7, which moved Entra ID authentication into a separate
package. With `Authentication=Active Directory Default` (or `Managed Identity`, `Interactive`, `Service Principal`) in
`Parameters` or `Raw`, add the `Microsoft.Data.SqlClient.Extensions.Azure` package to your application.
`Active Directory Password` is obsolete.

The connection settings are read from the `Database` section when they are first used, so registration does not
depend on the order of your `builder.Services` calls. A missing `Database` section throws `DatabaseException`
(`Database configuration section not found.`) when the host starts, or at the first database use if that comes first.
Up to 1.1.4 `AddDbSqlServer` threw it during registration, after building a second service provider.

### Logging

The library leaves logging configuration to the application. Up to 1.1.4 the Release build of `AddDbSqlServer` (the
NuGet package) silently raised the minimum level of `Microsoft.EntityFrameworkCore.Database.Command` to `Warning`, so
EF Core's SQL command logs were hidden whatever the application configured. From 1.1.5 the application's settings
apply, and EF Core logs each executed command at `Information`. To keep the old quiet logs, set the level in
configuration:

```json
{
  "Logging": {
    "LogLevel": {
      "Microsoft.EntityFrameworkCore.Database.Command": "Warning"
    }
  }
}
```

### Migrations

`AddDbSqlServer` applies pending EF Core migrations on startup. The default mode is `Gated`: the app starts at once, and every database use of a context waits until that context's migrations have been applied, so the app never runs against an old schema.

| `MigrationMode` | Startup | Database use while migrating | Failure |
|-----------------|---------|------------------------------|---------|
| `Gated` (default since 1.1.4) | Does not wait. The migration starts when the host starts, or at the first database use if that comes first (for example seeding before `app.Run()`). | Waits for that context's migration only. Each context is usable as soon as its own migration has been applied. | Every waiting and later use of the context throws `DatabaseMigrationException` (`Migration of {Context} failed.`, inner exception = the cause). The error is logged and the application is stopped. |
| `Blocking` | Waits. Migrations finish before any hosted service starts, so before the app serves requests (they run in `IHostedLifecycleService.StartingAsync`; registration order does not matter). All blocking contexts migrate together. | Not held. | Startup is aborted. |
| `Background` (the default before 1.1.4) | Does not wait. | Not held: the app may use the old schema. | The host stops. |

In every mode a context's startup migration has two steps:

1. **Check.** The context reads its pending migrations. The checks of all contexts run at the same time (at most 8 at once) and create nothing: a database that does not exist yet has every migration pending. A context with nothing pending is done. After a restart, each context is ready after one short query, whatever the other contexts do.
2. **Apply.** Contexts with pending migrations apply them database by database. Within one database they go one at a time, in registration order. Different databases migrate in parallel. A database that does not exist yet is created once, by the first context in its turn. Migrating several contexts of one database at the same time races: each tries to create a missing database (`Database '...' already exists`), which could happen in `Background` mode up to 1.1.3. SQL Server serializes the migrations of one database anyway.

A context's database is the server and database name of its connection string, compared case-insensitively. `.`, `(local)`, `localhost`, `127.0.0.1` and the machine name count as one server, and the default port 1433 is ignored. Connection strings that name the same database in other ways, such as an IP address and a DNS name, count as different databases.

What each mode waits for:
- `Gated`: startup waits for nothing. A database use of a context waits for that context only: its check and, if it has pending migrations, the earlier migrations of its database and its own.
- `Blocking`: startup waits for every blocking context. They all start together, so startup takes as long as the slowest database, not the sum. A context with nothing pending costs one check, and a context does not wait for other databases.
- `Background`: nothing waits.

`Gated` and `Blocking` contexts start when the host starts, in registration order. `Background` contexts start after them, when the host starts its services. A database use of a `Gated` context before the host starts starts that context at once.

A migration must not use another context. If it uses a context of the same database whose migration has not run yet, it fails at once instead of waiting forever. A context of another database is waited for.

Design-time tools (`dotnet ef`, the Package Manager Console) build the app without starting it. For them (`EF.IsDesignTime`) startup migrations are off and nothing waits, so `dotnet ef database update <migration>` and `dotnet ef migrations remove` act on the schema as it is.

#### Settings

Per context, for example inside a plugin:

```csharp
services.AddDbSqlServer<DatabaseContext>(options =>
{
    options.Mode = MigrationMode.Blocking; // not set: follow the global setting
    options.AutoMigrate = false;           // not set: follow the global setting
});
```

Global defaults, from the host:

```csharp
builder.Services.ConfigureDatabaseMigrations(options =>
{
    options.Mode = MigrationMode.Gated; // default
    options.AutoMigrate = true;         // default
});
```

or from configuration:

```json
"Database": {
  "Migrations": { "Mode": "Gated", "AutoMigrate": true }
}
```

For each setting, the value set for the context wins over the global value, which wins over the built-in default (`Gated`, `AutoMigrate = true`). In the global value, configuration overrides `ConfigureDatabaseMigrations`. The settings are read at startup, so the host may configure the globals before or after the plugins register their contexts. A change takes effect at the next start.

An invalid value stops the host when it starts. A value that does not convert (`"Mode": "Fast"`, `"AutoMigrate": "sometimes"`) throws `InvalidOperationException` naming the key. A number that is not a mode (`"Mode": "7"`, or `(MigrationMode)7` in code) fails options validation with `OptionsValidationException`. The section is bound by the configuration-binding source generator, without reflection.

#### Contexts registered with your own options

`AddDbSqlServer` and `AddDbContextSqlServer` put the gate (a connection interceptor) into the context options. If you register the context yourself and call `AddDbMigration`, add the gate to your options:

```csharp
services.AddDbContextFactory<MyContext>((serviceProvider, options) =>
{
    options.UseSqlServer(connectionString);
    options.AddMigrationGate<MyContext>(serviceProvider);
});
services.AddDbMigration<MyContext>(); // or AddDbMigration<MyContext>(MigrationMode.Blocking)
```

Without the gate, `Gated` falls back to `Blocking` and logs a warning. Once a context's migrations are applied, the gate costs one completed-check per connection open.

#### Health check

If the host uses ASP.NET Core health checks (`builder.Services.AddHealthChecks()`), a readiness check named `database-migrations` (tags `database`, `migrations`, `ready`) is added. It is Unhealthy while a `Gated` migration is in progress or has failed (with the cause as its exception), and Healthy once every context's migrations are applied. Its data lists each context's state. Contexts in `Blocking` or `Background` mode count as done. Hosts without `AddHealthChecks()` get nothing. The check has no `live` tag, so a liveness probe does not restart the app during a long migration. Map it to a readiness endpoint, for example `app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") })`.

#### Observability

Startup migrations publish metrics and traces under the name of the assembly that holds the code, **`Zonit.Extensions.Databases`**, for every provider. With OpenTelemetry, subscribe with `.AddMeter("Zonit.Extensions.Databases")` and `.AddSource("Zonit.Extensions.Databases")`. The meter is created through the app's `IMeterFactory`, which every .NET host registers.

| instrument | type | unit | attributes | answers |
|---|---|---|---|---|
| `zonit.databases.migration.duration` | histogram | `s` | `zonit.db_context.name`; `zonit.migration.outcome` = `up_to_date` \| `applied` \| `failed` \| `cancelled`; `error.type` with `failed` | how long the startup migration of each context took: from its start (the host start, or its first database use) until it was done. That covers the pending check, the wait for earlier migrations of the same database, and applying. In `Gated` mode it is the longest that a database use of the context waited. |
| `zonit.databases.applied_migrations` | counter | `{migration}` | `zonit.db_context.name` | how many EF Core migrations a start applied, per context |

- `zonit.db_context.name` is the full name of the DbContext type, and `error.type` the full name of the exception type.
- Outcomes: `up_to_date` (nothing was pending), `applied`, `failed` (the migration threw), `cancelled` (the host stopped first; not an error).
- The duration histogram advises bucket boundaries from 5 ms to 10 minutes.

**Traces.** Each context's migration is one internal span, `migrate {Context}` (the short type name), with the attributes `zonit.db_context.name` and `zonit.migration.outcome`. It is a root span: the migration belongs to the application, not to the request that may have started it. EF Core's and SqlClient's own spans nest under it. On failure the span's status is `Error`, `error.type` is set and the exception is recorded as an event.

**Cost.** With nobody listening nothing is measured: the duration takes its start timestamp only when the histogram has a listener, the span exists only when the activity source has one, and a recording that nobody listens to allocates nothing. The gate's open fast path, which every connection open of a gated context goes through, has no telemetry and allocates nothing.

**Logs.** Source-generated messages, in the category `Zonit.Extensions.Databases.Migrations.MigrationGate`, with stable event ids from the 2100–2199 block. Zonit.Extensions.Databases owns 2000–2999. No message carries a connection string.

| id | level | category | when |
|---|---|---|---|
| 2101 | Warning | `…Migrations.MigrationGate` | a `Gated` context's options lack the gate (`AddMigrationGate`): its migrations block startup instead |
| 2111 | Information | `…Migrations.MigrationGate` | a context is about to apply its pending migrations (their count) |
| 2112 | Information | `…Migrations.MigrationGate` | the same, when the pending migrations could not be read |
| 2113 | Information | `…Migrations.MigrationGate` | a context's migrations were applied |
| 2114 | Debug | `…Migrations.MigrationGate` | a context had nothing pending |
| 2121 | Error | `…Migrations.MigrationGate` | a context's migration failed (the exception) |
| 2122 | Critical | `…Migrations.MigrationGate` | `Gated`: the application stops because of that failure |
| 2123 | Debug | `…Migrations.MigrationGate` | reading the pending migrations failed (the exception); the context migrates in its turn anyway |

#### Upgrading from 1.1.3

- The default changed from background migration to `Gated`. To keep the old behaviour, set `Mode = MigrationMode.Background`, per context or globally.
- `MigrationOptions.UseBackgroundMigration` and `AddDbMigrationSqlServer<TContext>(bool)` were obsolete in 1.1.4 and are removed in 11.0.0. Replace `true` with `Mode = MigrationMode.Background` and `false` with `Mode = MigrationMode.Blocking`, set for that context (or `AddDbMigrationSqlServer<TContext>(MigrationMode)`).
- Code that finds the library's `MigrationEvent<TContext>` hosted services by type name, to migrate before startup, finds them only in `Background` mode. In `Gated` mode it finds nothing and no longer holds up startup; the gate keeps the app off the old schema instead.


## :test_tube: Testing Your Repositories

`Zonit.Extensions.Databases.Testing` runs your own context, registration and repositories in a test, on a database of
their own: SQLite in memory by default, or a real server. Nothing is faked; each `TestDatabase` starts empty with your
model's tables and removes the database when it is disposed.

```csharp
using Zonit.Extensions.Databases.Testing;

[Fact]
public async Task Publish_ShowsThePost()
{
    await using var database = await TestDatabase<AppDbContext>.CreateAsync(services =>
    {
        services.AddDbSqlServer<AppDbContext>();               // as the app registers it
        services.AddScoped<IBlogRepository, BlogRepository>();
    });

    var blogs = database.GetRequiredService<IBlogRepository>();
    await blogs.AddAsync(new Blog { Title = new Title("Hello") });

    await using var context = await database.CreateContextAsync();   // check the rows directly
    Assert.Equal(1, await context.Blogs.CountAsync());
}
```

- **Your registration, another database.** The helper replaces how the context is configured (provider, connection,
  `configureContext`) and keeps everything else you register. A context you do not register is registered with
  `AddDbContextFactory`. `Services` is one scope that lives as long as the database, like one request; logging is
  registered, hosted services (startup migrations) are not started.
- **SQLite in memory** (the default) is fast and needs nothing installed, and parallel operations work. It runs the
  SQL your model allows on SQLite: full-text search, SQL Server or PostgreSQL SQL in the model (default value SQL,
  computed columns) and provider column behaviour need a server.
- **A real server**: give a connection string to the server and set the provider. The helper creates a database with
  a unique name, builds the tables from the model (`EnsureCreated`, not your migrations) and drops it at the end; a
  database the string names is never used. Without a connection string it stays on SQLite, so the same test runs
  everywhere and on a server where one is set:

```csharp
await using var database = await TestDatabase<AppDbContext>.CreateAsync(
    AppServices,
    options => options
        .UseServer(Environment.GetEnvironmentVariable("TEST_SQLSERVER"),
            (builder, connectionString) => builder.UseSqlServer(connectionString))
        .ConfigureContext(builder => builder.EnableSensitiveDataLogging()));
```

On PostgreSQL, set `builder.UseNpgsql(connectionString)`, and `.UseZonitFullTextConfiguration("english")` when the
app sets a full-text configuration.


## :zap: Trimming and Native AOT

The packages are built with the trimming and AOT analyzers, and the library's own code has no unannotated warning.
The entry points that need EF Core's dynamic features say so with `[RequiresUnreferencedCode]` and
`[RequiresDynamicCode]`: `AddDbSqlServer`, `AddDbPostgreSql`, `AddDbMigration`, `DatabaseContextBase` and the
repositories. A trimmed or Native AOT app sees those warnings where it calls them. `TContext` of
`RepositoryContext<TContext>` and `AddDbMigration<TContext>` carries EF Core's own trimming annotation, and
`TImplementation` of `AddDatabaseExtension` keeps its constructors; any concrete class meets both.

EF Core decides the rest. Its Native AOT support is experimental, needs queries precompiled from the app's source
(`dotnet ef dbcontext optimize --precompile-queries --nativeaot`) and still reports trimming and AOT warnings when
publishing (about 750 distinct ones in a probe that uses both providers). Queries a repository composes at run time
(`Where`, `OrderBy`, `Include`, pages, DTO mapping) cannot be precompiled, so they do not run in a Native AOT app
today. Publish apps that use the repositories without Native AOT; `PublishTrimmed` reports the same EF Core warnings.


## :elephant: PostgreSQL

```csharp
builder.Services.AddDbPostgreSql<DatabaseContext>();
builder.Services.AddTransient<IBlogRepository, BlogRepository>();

internal class BlogRepository(RepositoryContext<DatabaseContext> context)
    : PostgreSqlRepository<Blog, DatabaseContext>(context), IBlogRepository;

public class DatabaseContext(DbContextOptions<DatabaseContext> options)
    : Zonit.Extensions.Databases.PostgreSql.DatabaseContextBase<DatabaseContext>(options);
```

`AddDbPostgreSql` reads the same `Database` section (`PostgreSqlDatabaseOptions`), with the context sections, the
migration settings and the health check described above. `Server` is the host; `Port` defaults to 5432; `Parameters`
takes Npgsql keywords (`SSL Mode=Require;Maximum Pool Size=50`); `FullTextConfiguration` is described in
[Full-Text Search](#on-postgresql). The second delegate configures Npgsql
(`npgsql => npgsql.EnableRetryOnFailure()`), the third the whole `DbContextOptionsBuilder`.

What differs from SQL Server:

- **String comparisons are case-sensitive.** `Where(x => x.Name == "ann")` does not find `Ann`, and `Contains`/
  `StartsWith` are case-sensitive too. Use `EF.Functions.ILike` in a repository method, a `citext` column, or a
  case-insensitive collation.
- **`DateTimeOffset` is `timestamp with time zone`**, which keeps the instant, not the offset: values read back in
  UTC, and Npgsql refuses to write an offset other than zero (`DeletedAt` is always written in UTC).
- **Value objects map to the same columns** as on SQL Server: `IpAddress` `varchar(45)`, `Country` `char(2)`, `Percent`
  `numeric(18,4)`. `IpAddress` is not `inet`: `inet` cannot hold `IpAddress.Empty` except as `NULL`, which EF Core
  does not allow for a non-nullable value object.
- **Migrations are per provider.** A context's migrations hold provider-specific SQL; to target both, keep a
  migrations assembly per provider (`npgsql => npgsql.MigrationsAssembly("App.Migrations.PostgreSql")`).


## :arrow_up: Upgrading to 11.0

Version 11 targets `net11.0` and EF Core 11 only; 1.1.x stays on `net8.0`-`net10.0`.

- **Lists are never `null`: `GetListAsync` and `SelectAsync` are replaced by `ToListAsync`.** In 1.1.x they returned
  `null` when no rows matched. Changing only their return type would have kept `?? []` and `is null` checks compiling
  with a changed meaning, so the old names are now compile errors (`CS0619`) that name the replacement:

  | 1.1.x | 11.0 |
  |-------|------|
  | `GetListAsync()` (query and repository) | `ToListAsync()` |
  | `GetListAsync<TDto>()` | `ToListAsync<TDto>()` |
  | `SelectAsync(x => ...)` | `ToListAsync(x => ...)` |

  The result is an empty list when no rows match: remove `?? []`, `?? new List<T>()` and `is null` / `!= null` checks
  on it, and replace "not found" branches with `Count == 0`. A library compiled against 1.1.x still binds to the old
  methods, which now return an empty list.
- **`DeleteAsync` always deletes; a soft delete is `SoftDeleteAsync`.** In 1.1.x `DeleteAsync` soft-deleted every
  `ISoftDeletable` entity unless the call passed `forceDelete: true`. In 11.0 `DeleteAsync` and `DeleteRangeAsync`
  always remove the rows, also of `ISoftDeletable` entities, and take only the entity or the key and a
  `CancellationToken`. The new `SoftDeleteAsync` and `SoftDeleteRangeAsync` set `DeletedAt` and call `OnSoftDelete`;
  they are extension methods that compile only for `ISoftDeletable` entities (see
  [Soft Delete with ISoftDeletable](#soft-delete-with-isoftdeletable)). Reads still hide soft-deleted rows.

  | 1.1.x | 11.0 |
  |-------|------|
  | `DeleteAsync(x)` on an `ISoftDeletable` entity (soft) | `SoftDeleteAsync(x)` |
  | `DeleteAsync(x, forceDelete: true)` / `DeleteAsync(x, true)` | `DeleteAsync(x)` |
  | `DeleteAsync(x)` on any other entity | unchanged |
  | `DeleteRangeAsync()` (always hard) | unchanged; `SoftDeleteRangeAsync()` is new |

  Calls that pass `forceDelete`, by name or by position, no longer compile. **`DeleteAsync(x)` on an `ISoftDeletable`
  entity still compiles and now removes the row**: search for `DeleteAsync(` on those entities and change it to
  `SoftDeleteAsync(` where the row should stay. A mock of a repository interface needs `ISoftDeleteProvider<T>` for
  `SoftDeleteAsync` (Moq: `mock.As<ISoftDeleteProvider<Blog>>()`).
- **Unused public types are removed**: `Context<TContext>`, `IContext<TContext>`, `IContextBase` and `ContextBase`
  (and the `Context<TContext>` service `AddDbSqlServer` registered), `RepositoryAttribute`, and the
  `Zonit.Extensions.Databases.Accessors` namespace with its source generators, which were never packed.
  `DbContextFactoryAdapter<TContext>` and `SqlServerQueryBuilder<TEntity>` are internal; `QueryBuilderBase`,
  `QueryState`, `IncludeInfo` and `OrderingInfo` are infrastructure for provider packages, hidden from IntelliSense.
- **Edits and deletes no longer attach the loaded graph** (#4). `UpdateAsync(entity)` and `DeleteAsync(entity)` attached
  every entity reachable from the one given, so a graph read with `Include` that held one related row twice (a no-tracking
  read materializes it once per reference) threw "another instance with the same key value is already being tracked",
  and an update wrote the related rows back with the values they were read with. Now only the given row and its owned
  types are written. If you relied on `UpdateAsync(parent)` to insert or update children, save them through their own
  repository. A hard `DeleteAsync(entity)` no longer deletes or detaches loaded children itself: the database's delete
  rule decides, so a relationship configured `Restrict` or `ClientSetNull` now fails instead of nulling the loaded rows.
- **Edits write only what changed**: `UpdateAsync(id, action)`, soft deletes and `RestoreAsync` used to mark every
  column modified, which overwrote a concurrent change to another column. They also work on a context that defaults to
  no tracking; on one, `UpsertAsync` of an existing row used to save nothing.
- **Each context can have its own connection**: `Database:Contexts:{ContextTypeName}` overrides the shared `Database`
  settings for that context, and a new `AddDbSqlServer` overload gives the whole `DbContextOptionsBuilder` (see
  *Connection Settings*). Nothing changes for applications with one database.
- **`modelBuilder.UseZonitValueObjects()` is removed** (a compile error that names the replacement): call
  `configurationBuilder.UseZonitValueObjectConventions()` in `ConfigureConventions`, which `DatabaseContextBase`
  already does. Explicit configuration in `OnModelCreating` wins over the conventions.
- **Startup migrations** work as in 1.1.4 (see [Upgrading from 1.1.3](#upgrading-from-113) when coming from
  an older 1.1.x): `Gated` is the default, and the obsolete `MigrationOptions.UseBackgroundMigration` and
  `AddDbMigrationSqlServer<TContext>(bool)` are removed; set `Mode` instead (`true` was `MigrationMode.Background`,
  `false` was `MigrationMode.Blocking`).
- **Startup migrations run in parallel where they can** (see [Migrations](#migrations)). 1.1.4 ran them one at a
  time across the whole process. Now the pending checks of all contexts run together, and a context with nothing
  pending is ready right after its check. Only migrations of the same database run one at a time, in registration
  order; different databases migrate in parallel. `Blocking` startup takes as long as the slowest database. A
  migration that uses a context of another database now waits for it instead of failing.
- **Observability**: startup migrations publish the meter and activity source `Zonit.Extensions.Databases`
  and log with event ids 2101–2123 in the category `Zonit.Extensions.Databases.Migrations.MigrationGate` (see
  [Observability](#observability)). The log messages keep their text. 11.0.0-preview.1 used
  `Zonit.Extensions.Databases.SqlServer` and `Zonit.Extensions.Databases.SqlServer.Migrations.MigrationGate`.
- **Settings validation**: a number that is not a mode in `Database:Migrations:Mode` (`"7"`) now fails with
  `OptionsValidationException` instead of `InvalidOperationException`.
- **Soft-deleted rows are hidden** in contexts deriving from `DatabaseContextBase` (see
  [Soft-Deleted Rows Are Hidden](#soft-deleted-rows-are-hidden)): reads and `GetByIdAsync` no longer return them, and
  `SoftDeleteAsync(id)` returns `false` for a row that is already soft-deleted (`DeleteAsync(id)` removes it). Use
  `WithDeleted()` where you need them, or `EnableSoftDeleteFilter => false` to keep the old behavior.
- **A second soft delete keeps the first `DeletedAt`.** `SoftDeleteAsync(entity)` returns `false` and writes nothing
  when the object's `DeletedAt` is set or its row is already soft-deleted (the object was read earlier), as the id
  overloads do; in 1.1.x a soft delete of such an object stamped a new `DeletedAt`. It also returns `false` for an
  object whose row does not exist, where 1.1.x threw `DbUpdateConcurrencyException`.
- `RestoreAsync` throws `InvalidOperationException` for an entity that does not implement `ISoftDeletable` before it
  queries, and no longer ignores your other query filters.
- **`.Extension(...)` fails loudly and loads a page at once** (see *Extension Properties*).
  A read throws `InvalidOperationException` when no `IDatabaseExtension<T>` is registered for the property, when the
  expression is not a property of the entity, or when there is no `Guid` `{Property}Id`; in 1.1.x the property stayed
  `null`. Providers are called once per extension per read with the distinct ids (`InitializeManyAsync`), in one DI
  scope, instead of once per row in a scope each; existing providers keep working, and can implement
  `InitializeManyAsync` to load the page in one request.
- **`UpdateRangeAsync` writes only what the action changed.** In 1.1.x it marked every column of every selected row
  modified, so a concurrent change to another column was overwritten, and its count included rows the action left
  unchanged. It now writes only the changed columns of the changed rows and counts only those. It returns `int`, 0
  when no row changed; 1.1.x and 11.0.0-preview.1 returned `int?` and `null` there, so `?? 0` and `is null` checks on
  the result no longer compile.
- **Value-object configuration**: `DatabaseContextBase` used to overwrite your own `HasMaxLength`/`HasPrecision` on a
  value-object property; it now applies, so the next migration may change those columns.
- **Stored value objects always read back** (Zonit.Extensions 11.0 is stricter on input). `Currency` accepts only ISO
  4217 and listed crypto codes, `Title`/`Description` count `MaxLength` in UTF-16 chars rather than graphemes, and
  `Url` is capped at 2048. Rows are an archive, so the converters read through `Currency.FromStorage`,
  `Title.FromStorage`, `Description.FromStorage` and `Url.FromStorage`: a code 1.1.x accepted that is no longer
  listed, or a title, description or URL past the new limit (possible in a column configured wider than the default,
  or a JSON column), reads back unchanged and writes back unchanged, instead of failing the query. New input is still
  checked strictly. Nothing to do for the default mappings; a converter of your own that calls `new Currency(v)`,
  `new Title(v)` or `Url.TryCreate` should call `FromStorage` instead.
- **Split queries**: only queries that load a collection are split, and the context's `UseQuerySplittingBehavior` is
  respected. A split query can throw `DbQueryConcurrencyException` (see
  [Single and Split Queries](#single-and-split-queries)).
- **Compatibility level 160** is EF Core 11's default: set `Database:CompatibilityLevel` on SQL Server 2019.
- **Connection string**: `Raw` and `Port` are now used, and an invalid keyword in `Parameters` fails at startup.
- **Microsoft.Data.SqlClient 7**: Entra ID authentication needs `Microsoft.Data.SqlClient.Extensions.Azure`.
- `IFilterableQuery<TEntity>` has new members (`AsSingleQuery`, `AsSplitQuery`, `WithDeleted`, `OnlyDeleted`), which
  a custom implementation must add. A custom `IDatabaseRepository<TEntity>` or query implements `ISoftDeleteProvider<TEntity>`
  or `ISoftDeleteRangeProvider<TEntity>` to support `SoftDeleteAsync`/`SoftDeleteRangeAsync`; without it they throw
  `NotSupportedException`.

EF Core 11 changes that concern your own code rather than this library (see the
[EF Core 11 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)):

- The `EFOptimizeContext` MSBuild property is removed; use `EFScaffoldModelStage` and `EFPrecompileQueriesStage`
  (`build` or `publish`).
- Owned JSON collections without a key (`OwnsMany(..., b => b.ToJson())`) are obsolete and log
  `OwnedEntityMappedToJsonCollectionWarning`; map them with `ComplexCollection(..., b => b.ToJson())` or give the owned
  type a key. The library maps none.
- New migrations get class names with the migration ID (`_20261118152232_AddBlog`), and the EF tools packages no longer
  bring in `Microsoft.EntityFrameworkCore.Design`: reference it in the project you run `dotnet ef` against.

### Coming from 11.0.0-preview.1

- **The shared EF Core code moved into `Zonit.Extensions.Databases`**, which the provider packages bring in. The public
  SQL Server names (`SqlServerRepository`, `DatabaseContextBase`, `RepositoryContext`, `ModelBuilderExtensions`,
  `AddDbSqlServer`) keep their namespaces. Types that only the library used are internal now: the value converters,
  `SoftDeleteQueryFilterConvention`, `QueryBuilderBase`, `QueryState`, `IncludeInfo`, `OrderingInfo`.
- **`CompatibilityLevel` moved to `SqlServerDatabaseOptions`.** The `Database:CompatibilityLevel` key is unchanged;
  code that set `DatabaseOptions.CompatibilityLevel` configures `SqlServerDatabaseOptions` instead.
  `DatabaseOptions.Port` is `int?`: `null` (the default) means the provider's port.
- **Telemetry and log names** are `Zonit.Extensions.Databases` and `Zonit.Extensions.Databases.Migrations.MigrationGate`
  (see [Observability](#observability)).
- **`AddDbMigration<TContext>()`** registers a startup migration for a context you register yourself, on any provider;
  `AddDbMigrationSqlServer` forwards to it. `AddDatabaseExtension`, `ConfigureDatabaseMigrations` and `AddDbMigration`
  are in `DatabaseServiceCollectionExtensions` (still namespace `Zonit.Extensions`); only a static call through the
  old class name, `ServiceCollectionExtensions.AddDatabaseExtension(...)`, needs the new one.
- **`SqlServerRepository<TEntity>`** lost its protected constructor `(IDbContextFactory<DbContext>, IServiceProvider,
  bool)`; derive from `SqlServerRepository<TEntity, TContext>` or use the public constructor.
- **`UpdateRangeAsync` returns `int`**, 0 when no row changed (was `int?`, `null`).
- **Full-text terms are parameters.** `WhereFullText`/`WhereFreeText` used to put the term into the SQL as a literal, so
  every term compiled a new query and a new plan.
- **Pages**: `ToPageAsync` and `ToLastPageAsync` on `IOrderedQuery<TEntity>` return a `Page<T>` (see [Pages](#pages)).
  A custom implementation of `IOrderedQuery<TEntity>` must add them.
- **Trimming annotations**: `TContext` of `RepositoryContext<TContext>`, `AddDbMigration<TContext>` and
  `AddDbMigrationSqlServer<TContext>` has EF Core's `[DynamicallyAccessedMembers]` annotation. A concrete context meets
  it; generic code that passes its own `TContext` on gets IL2091 under trim analysis until it adds the same annotation.
  See [Trimming and Native AOT](#zap-trimming-and-native-aot).
- **Testing helper**: the new `Zonit.Extensions.Databases.Testing` package runs your context and repositories on
  SQLite in memory or a real server (see [Testing Your Repositories](#test_tube-testing-your-repositories)).
- **Extensions of related entities**: `.Extension(navigation, property)` on `IFilterableQuery<TEntity>` and
  `IDatabaseRepository<TEntity>` (see [Extensions of Related Entities](#4-extensions-of-related-entities)). A custom
  implementation of those interfaces must add the two overloads.

### Coming from 1.1.4 or earlier

11.0 includes the 1.1.5 changes:

- **Bulk operations honour ordering and paging.** `DeleteRangeAsync` and `UpdateRangeAsync` affect the rows a read of the same query would return; up to 1.1.4 they ignored `OrderBy`, `Skip` and `Take` and affected every matching row. See [Bulk Update and Delete](#bulk-update-and-delete).
- **Real navigations are no longer ignored.** `IgnoreExtensionProperties` keeps an `X` + `XId` pair whose type the app maps (a `DbSet`, explicit configuration, an owned type). If your model has one, EF Core reports pending model changes: add a migration for the new foreign key, or keep the old mapping with `[NotMapped]`. See [Entity Model](#2-entity-model-no-notmapped-needed).
- **No registration-time failure.** A missing `Database` section throws `DatabaseException` when the host starts (or at the first database use) instead of inside `AddDbSqlServer`, and no second service provider is built.
- **EF Core command logs follow your logging configuration.** The Release build no longer forces `Microsoft.EntityFrameworkCore.Database.Command` to `Warning`. To keep the old quiet logs, set that category to `Warning` under `Logging:LogLevel`. See [Logging](#logging).
- **`Url` reads relative URLs.** A stored relative URL reads back as stored instead of failing the query; a value that does not parse reads as `Url.Empty`.
- **New value objects mapped:** `Percent` (`decimal(18,4)`), `Slug` (`varchar(120)`) and `UserAgent` (`varchar(512)`). A property switched to one of these types keeps an existing column through explicit configuration.


## :robot: AI Assistant Instructions

The packages carry short, example-first guides for AI assistants and **install them into your repository when you
build**. The authored docs are in [`Instruction/`](Instruction/), one folder per package; each package installs only
its own, so a project that references `Zonit.Extensions.Databases.SqlServer` gets the core, Abstractions and SQL
Server guides, and `Zonit.Extensions.Databases.Testing` adds the testing guide.

The installer writes into the workspace root (the nearest folder above the project holding `.git` or a solution file):

| Output | Written when |
|---|---|
| `.zonit/extensions/databases/*.md` and a block in `.zonit/index.md` | an editor below is detected |
| `.claude/skills/zonit-extensions-databases/SKILL.md` and a block in `CLAUDE.md` | `.claude/` or `CLAUDE.md` exists |
| `.cursor/rules/zonit-databases*.mdc` | `.cursor/` exists |
| `.github/instructions/zonit-databases-*.instructions.md` and a block in `.github/copilot-instructions.md` | `.vscode/`, `.github/instructions/` or `copilot-instructions.md` exists |

Nothing is written when no editor is detected, or on CI (`ContinuousIntegrationBuild=true`). A file is rewritten only
when its content changes, and the blocks between `<!-- ZONIT:databases START -->` and `END` never touch the rest of the
file. Every project of a solution writes the same files, whichever packages it references. To drop the guide of a
package you removed, delete `.zonit/extensions/databases/` and build.

Knobs, in your `.csproj` or `Directory.Build.props`:

```xml
<PropertyGroup>
  <ZonitDbInstructions>false</ZonitDbInstructions>          <!-- master off switch -->
  <ZonitDbEditors>auto</ZonitDbEditors>                     <!-- auto | all | none | cursor;claude -->
  <ZonitDbInstructionsRoot>.zonit</ZonitDbInstructionsRoot>  <!-- relocate the doc tree -->
  <ZonitDbInstructionsAnchor>$(MSBuildThisFileDirectory)</ZonitDbInstructionsAnchor>
</PropertyGroup>
```

## :information_source: For more examples
See the `Example` project included in the repository.

## :test_tube: Running the tests

`dotnet test` runs the unit tests on SQLite and the in-memory provider, and checks the SQL each provider sends without
a server. The integration tests (column types, bulk statements, split queries, migrations, one database per context,
PostgreSQL full-text search) run once per provider whose server is set, as a connection string without a database;
each test creates its own database and drops it. The others are reported as skipped:

```powershell
$env:ZONIT_TEST_SQLSERVER = 'Server=(localdb)\MSSQLLocalDB;Integrated Security=True'
$env:ZONIT_TEST_POSTGRESQL = 'Host=localhost;Username=postgres;Password=<password>'
dotnet test
```

The *Build and Test* workflow runs all of them against SQL Server and PostgreSQL containers on every pull request, and
fails when any test was skipped.
