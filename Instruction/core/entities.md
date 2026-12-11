---
description: "Entities in our style: plain classes, a provider-generated Guid Id, Zonit value objects for typed columns, a status enum instead of deleting rows, UTC …At times and naming; which indexes to add and which EF Core already creates."
globs: "**/Entities/*.cs,**/*DbContext.cs,**/*DatabaseContext.cs"
---

# Entities and indexes

## An entity

```csharp
public class Product
{
    public Guid Id { get; set; }                               // generated on Add: never assign it

    public ProjectModel? Project { get; set; }                 // extension property (extensions.md)
    public Guid? ProjectId { get; set; }

    public Guid CategoryId { get; set; }                       // navigation: Category has a DbSet
    public Category? Category { get; set; }

    public Culture Culture { get; set; }
    public UrlSlug Slug { get; set; }
    public Title Title { get; set; }
    public Description Description { get; set; }
    public Content Content { get; set; }
    public Asset? Cover { get; set; }
    public Price Price { get; set; }
    public Currency Currency { get; set; }

    public ProductStatus Status { get; set; } = ProductStatus.Draft;

    public ICollection<ProductImage> Images { get; set; } = [];

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
}

public enum ProductStatus { Draft = 0, Published = 1, Archived = 2 }
```

## Rules

- A plain class with `{ get; set; }` properties: no base class, no constructor. An interface such as `ISoftDeletable`
  is fine.
- `public Guid Id { get; set; }` with no initializer. EF Core generates it when the row is added: on SQL Server a
  value that sorts in `uniqueidentifier` order, on PostgreSQL a UUIDv7 (time-ordered). An assigned
  `Id = Guid.NewGuid()` is kept and inserts at random places in the clustered primary key on SQL Server.
  `Guid.CreateVersion7()` is no better there: SQL Server compares the last bytes first, so v7 values arrive in random
  order.
- Typed columns use a Zonit value object (table below). A plain `string` gets a length:
  `[MaxLength(64)] public string SourceKey { get; set; } = "";`. Without one it is `nvarchar(max)`/`text`.
- Records are an archive: a status enum (`Draft`, `Published`, `Archived`, or a `Trash` member) instead of deleting
  rows. Enums are stored as `int`: give members explicit values and never renumber them. `ISoftDeletable` is for rows
  that must disappear from every read and stay recoverable (crud.md).
- Times are `DateTime` in UTC and end in `At`: `CreatedAt = DateTime.UtcNow`, `UpdatedAt` (`DateTime?`, set on each
  change), `PublishedAt`, `ExpiresAt`, `RevokedAt`. SQL Server stores `datetime2` (read back as `Unspecified`: treat it
  as UTC); PostgreSQL stores `timestamp with time zone` and Npgsql rejects a `DateTime` that is not UTC.
  `ISoftDeletable.DeletedAt` is the one `DateTimeOffset?`.
- An extension property is `X` + `XId`, without `[NotMapped]`. A real navigation is the same pair where `X` has a
  `DbSet` (usage.md).
- Collections are `ICollection<T>` initialized with `= []`.
- A value object is a struct and never `null`: test `HasValue`. A column that must hold `NULL` is `T?` (`Asset?`,
  `Country?`, `Percent?`).

## Naming

| | |
|---|---|
| Entity | singular noun: `Product`; a join entity `ProductCategory` |
| `DbSet` | plural: `Products` |
| Key, foreign key | `Id`; `{Navigation}Id` (`CategoryId`) |
| Status enum | `{Entity}Status` (`ProductStatus`) |
| Times | `CreatedAt`, `UpdatedAt`, `…At` |
| Flags | `Is…`, `Has…` (`IsPrimary`) |
| Collections | plural (`Images`) |
| Tables | `modelBuilder.SetPrefix("Kemavo", "Catalogs")` → `[Kemavo].[Catalogs.Product]` |

## Value objects for columns

| Value object | Column (SQL Server) | For |
|---|---|---|
| `Title` | `nvarchar(60)` | names, headings |
| `Description` | `nvarchar(160)` | summaries, meta descriptions |
| `Content` | `nvarchar(max)` | HTML or Markdown bodies |
| `UrlSlug` | `nvarchar(200)` | an address segment generated from a title |
| `Slug` | `varchar(120)` | an exact key that other code references (`brent-crude`) |
| `Url` | `nvarchar(2048)` | links, absolute or relative |
| `Culture` | `nvarchar(10)` | the row's language (`pl-PL`) |
| `Country` | `char(2)` | ISO 3166-1 alpha-2 |
| `Currency` | `nvarchar(10)` | ISO 4217 or listed crypto code |
| `Price` / `Money` | `decimal(19,8)` | amounts: `Price` non-negative, `Money` signed (balances, transactions) |
| `Percent` | `decimal(18,4)` | rates in percent units (23.5 = 23.5 %) |
| `Asset` | `varbinary(max)` | a file with its name and MIME type |
| `FileSize` | `bigint` | sizes in bytes |
| `Color` | `nvarchar(100)` | OKLCH colours |
| `IpAddress` | `varchar(45)` | IPv4 / IPv6 |
| `UserAgent` | `varchar(512)` | the normalized `User-Agent` header |
| `Schedule` | `varbinary(20)` | recurring schedules |

`Price`/`Money` hold only the amount: add a `Currency` column next to them. Rules for reading stored values and
keeping an existing column: value-objects.md.

## Indexes

EF Core already creates these; do not add them again:

- The primary key on `Id` (clustered on SQL Server). Never `HasIndex(x => x.Id)`.
- One index per foreign key, unless another index or key starts with the foreign key's columns:
  `HasIndex(x => new { x.ProductId, x.Position })` replaces the `ProductId` index, `(Position, ProductId)` does not.
- A unique constraint per alternate key (`HasAlternateKey`).

Add what the queries need:

```csharp
modelBuilder.Entity<Product>(e =>
{
    e.HasIndex(x => new { x.Culture, x.Slug }).IsUnique();               // natural key: one slug per language
    e.HasIndex(x => new { x.ProjectId, x.Status, x.CreatedAt });         // a list: filters, then the order
});
```

- **Natural keys are unique indexes**: a slug per culture, a code, a token. On an `ISoftDeletable` entity
  add `.HasFilter("[DeletedAt] IS NULL")` (PostgreSQL: `"\"DeletedAt\" IS NULL"`) so a deleted row does not keep its
  slug. On SQL Server EF Core gives a unique index over a nullable column `WHERE [Column] IS NOT NULL`: rows with a null
  `ProjectId` are not checked. An explicit `HasFilter` replaces that filter.
- **Lists and pages**: equality filters first, then the `OrderBy` columns, then the key (pages.md). SQL Server adds the
  clustered key to a non-unique index itself. One index serves both directions of an order; `IsDescending` is only for
  mixed directions.
- **Included columns** (`IncludeProperties`) only for a query you measured.

Do not add:

- A single-column index on a `bool` or a status with a few values (`HasIndex(x => x.Status)`): put it first in a
  composite index that the query uses.
- An index per column, or an index that is the start of another one (`Status` next to `(Status, CreatedAt)`).
- An index on `Content` or another unbounded string: on SQL Server the column becomes `nvarchar(450)` and longer values
  fail to save. Nor on `Url`: a SQL Server entry over 1700 bytes (850 characters) fails on insert, and PostgreSQL
  rejects B-tree entries over about 2.7 kB. Index the slug.
