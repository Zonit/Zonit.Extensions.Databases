---
description: "Fluent reads: Where, Include/ThenInclude, ordering, ToListAsync (never null) with DTO and selector forms, FirstOrDefaultAsync, CountAsync/AnyAsync, soft-deleted rows, split queries and full-text search."
globs: "**/*Repository.cs"
---

# Queries

Every read starts on the repository and ends in one executing call. Reads are no-tracking.

```csharp
IReadOnlyList<Blog> all     = await repo.ToListAsync();
IReadOnlyList<Blog> drafts  = await repo.Where(x => x.IsDraft).OrderByDescending(x => x.Created).ToListAsync();
Blog? one                   = await repo.Where(x => x.Id == id).FirstOrDefaultAsync(); // null if none
Blog? byId                  = await repo.GetByIdAsync(id);                         // Guid or int key
int count                   = await repo.Where(x => x.IsDraft).CountAsync();
bool exists                 = await repo.Where(x => x.Title == title).AnyAsync();
```

## Rules

- `ToListAsync` returns an empty list, never `null`. Do not write `?? []`, `is null` or `!= null` on it; test `Count == 0`.
- `GetListAsync`, `GetListAsync<TDto>` and `SelectAsync` are 1.1.x names and do not compile (CS0619): use the three
  forms of `ToListAsync` below.
- After `Skip` only `Take`, an executing call or a bulk operation follows; after `Take`, only the last two. For
  pages use pages.md, not `Skip`/`Take`.
- `Take(0)` returns no rows without a query; a negative count throws `ArgumentOutOfRangeException`.

## Results: entity, DTO, projection

```csharp
IReadOnlyList<Blog>    rows   = await repo.Where(x => x.IsPublished).ToListAsync();
IReadOnlyList<BlogDto> dtos   = await repo.Where(x => x.IsPublished).ToListAsync<BlogDto>();  // mapped after the read
var titles                    = await repo.OrderBy(x => x.Title).ToListAsync(x => new { x.Id, x.Title }); // in SQL
BlogDto? dto                  = await repo.GetByIdAsync<BlogDto>(id);
```

Prefer the selector form for lists that show a few columns: only those columns are read.

The `<TDto>` forms (`ToListAsync<TDto>`, `FirstOrDefaultAsync<TDto>`, `GetByIdAsync<TDto>`, `ToPageAsync<TDto>`, `AddAsync<TDto>`)
map the read entities with the `IMappingService` registered in DI. Without one, only the entity type or a base type
of it works as `TDto`; any other type throws `InvalidOperationException`. An `IMappingService` implements
`TDto? Map<TDto>(object? entity)` and `IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities)`, which never
returns `null`. For a DTO of a few columns, the selector form needs no mapper.

## Include

```csharp
var blog = await repo
    .Include(x => x.Comments.Where(c => c.IsApproved))   // filtered collection include
        .ThenInclude(c => c.Author)
    .Include(x => x.Category)
    .Where(x => x.Id == id)
    .FirstOrDefaultAsync();
```

`ThenInclude` after a collection continues from each element (`IncludableQueryExtensions`, as in EF Core).

A query that includes a collection runs as a split query (one statement per collection). Choose per query with
`.AsSingleQuery()` (one statement with joins, one snapshot) or `.AsSplitQuery()`. A context-level
`UseQuerySplittingBehavior` wins over the default. If rows change between the statements of a split query, the read
retries once on a new context, then throws `DbQueryConcurrencyException`; use `AsSingleQuery()` for such data.

## Soft-deleted rows

Rows of `ISoftDeletable` entities with `DeletedAt` set are hidden from every read, `GetByIdAsync` and `Include`.

```csharp
var withDeleted = await repo.AsQuery().WithDeleted().ToListAsync();
var deleted     = await repo.Where(x => x.Archived).OnlyDeleted().ToListAsync();
```

`WithDeleted()`/`OnlyDeleted()` exist on the query, not on the repository: start with `AsQuery()` or `Where(...)`.

## Full-text search

The term is sent as a parameter. `WhereFullText`/`WhereFreeText` are on the query, not on the repository.

```csharp
var hits  = await repo.AsQuery().WhereFreeText(x => x.Content, "database tuning").ToListAsync();
var exact = await repo.Where(x => x.IsPublished).WhereFullText(x => x.Title, "\"query store\"").ToListAsync();
```

- SQL Server: `CONTAINS` / `FREETEXT`; needs a full-text index in the model (sqlserver.md).
- PostgreSQL: `websearch_to_tsquery` / `plainto_tsquery`, text search configuration `simple` unless set
  (postgresql.md).
- Ranked results (`FreeTextTable`, `ts_rank`) and search by meaning (embeddings) are repository methods over
  `CreateContextAsync()`.
