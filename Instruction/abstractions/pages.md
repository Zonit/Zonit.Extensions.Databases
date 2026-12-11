---
description: "Pages: ToPageAsync/ToLastPageAsync on an ordered query, Page<T>, numbering from the oldest row, the last page as the default, a Blazor query-string pager, the COUNT cost and the index to add."
---

# Pages

```csharp
Page<Post> page = await posts.Where(p => p.IsPublished)
    .OrderBy(p => p.Created)
    .ToPageAsync(pageNumber: 3, pageSize: 20);

Page<Post> last = await posts.Where(p => p.IsPublished).OrderBy(p => p.Created).ToLastPageAsync(pageSize: 20);
Page<string> titles = await posts.OrderBy(p => p.Created).ToPageAsync(p => p.Title, 1, 20);  // projected in SQL
Page<PostDto> dtos  = await posts.OrderBy(p => p.Created).ToPageAsync<PostDto>(1, 20);       // mapped
```

| `Page<T>` | |
|---|---|
| `Items` | the rows of this page, never null, in the query's order |
| `Number`, `Size` | this page's number (from 1) and size |
| `TotalCount`, `PageCount` | rows and pages of the whole query; `PageCount` is 0 when there are no rows |
| `HasPrevious`, `HasNext` | `Number > 1`, `Number < PageCount` |

## Rules

- `ToPageAsync` exists only after `OrderBy`/`OrderByDescending`: an unordered page does not compile. The primary key is
  appended as the last ordering, so no row appears on two pages.
- Number from the oldest: order ascending by creation (`OrderBy(p => p.Created)`). Page 1 holds the oldest rows, the
  last page the newest. New rows only change the last page and add pages, so `?page=3` keeps its rows and can be
  cached and linked.
- Show the newest rows by default with `ToLastPageAsync`; reverse `Items` in the view for newest-first.
- A page past the end returns no rows with correct counts. A page number or size below 1 throws
  `ArgumentOutOfRangeException`.
- Do not page with `Skip`/`Take` + `CountAsync`: `ToPageAsync` does both on one context, reads late pages in reverse
  order, so the last page costs as little as the first, and selects a page's keys before its rows, so a middle page
  of a large table does not read the rows it skips.
- Infinite scroll over a very large table (keyset: `WHERE (Created, Id) > (@lastCreated, @lastId)`) is a repository
  method over `CreateContextAsync()`.

## Blazor pager

```razor
@page "/posts"
@inject IPostRepository Posts

@foreach (var post in page?.Items.Reverse() ?? [])
{
    <PostCard Post="post" />
}

@if (page is { HasPrevious: true })
{
    <a href="/posts?page=@(page.Number - 1)">Older</a>
}
@if (page is { HasNext: true })
{
    <a href="/posts?page=@(page.Number + 1)">Newer</a>
}

@code {
    [SupplyParameterFromQuery(Name = "page")]
    public int? PageNumber { get; set; }

    private Page<Post>? page;

    protected override async Task OnParametersSetAsync()
    {
        var query = Posts.Where(p => p.IsPublished).OrderBy(p => p.Created);
        page = PageNumber is int number and > 0
            ? await query.ToPageAsync(number, 20)
            : await query.ToLastPageAsync(20);
    }
}
```

## Cost and the index to add

Each page read is two statements: a `COUNT` over the filter, then the page. A page that skips rows is read keys first:
a subquery takes the page's primary keys with `OFFSET`/`FETCH` from whichever end is nearer, and the outer query loads
those rows (`WHERE Id IN (…)`) with the includes and the projection; the first and last pages skip nothing and are read
directly. An entity without a single-column primary key is paged with `OFFSET`/`FETCH` on the query itself. The
count and the subquery use the same `WHERE`: your filter, the soft-delete filter (`DeletedAt IS NULL`) and full-text
conditions. Without an index both scan the table. Add one index whose key is the equality filter columns, then the
order columns, then the primary key; the subquery then reads only that index:

```csharp
modelBuilder.Entity<Post>()
    .HasIndex(p => new { p.IsPublished, p.Created, p.Id })
    .HasFilter("[DeletedAt] IS NULL");     // ISoftDeletable on SQL Server; PostgreSQL: "\"DeletedAt\" IS NULL"
```

The counts are not one snapshot with the rows: a row written between the two statements can shift a page boundary. If
that matters, read the page in a repository method inside a snapshot transaction.
