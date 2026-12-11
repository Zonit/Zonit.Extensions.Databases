---
description: "Value-object columns: the types and lengths DatabaseContextBase maps by convention, reads that never fail on old data, and keeping an existing column when a property becomes a value object."
globs: "**/*DbContext.cs,**/*DatabaseContext.cs"
---

# Value objects in the model

A context deriving from `DatabaseContextBase` maps Zonit.Extensions value objects without configuration (plain
`DbContext`: `configurationBuilder.UseZonitValueObjectConventions()` in `ConfigureConventions`).

| Value object | SQL Server column | Notes |
|---|---|---|
| `Title` | `nvarchar(60)` | |
| `Description` | `nvarchar(160)` | |
| `Content` | `nvarchar(max)` | |
| `UrlSlug` | `nvarchar(200)` | |
| `Slug` | `varchar(120)` | never repaired on read: `"Gold"` reads as `Empty` |
| `Url` | `nvarchar(2048)` | absolute and relative |
| `Culture` | `nvarchar(10)` | up to 10 characters: a longer code (`ca-ES-valencia`) fails on save; `HasMaxLength(20)` for it |
| `Currency` | `nvarchar(10)` | |
| `Price`, `Money` | `decimal(19,8)` | `Price` non-negative |
| `Percent` | `decimal(18,4)` | percent units; no `Empty`, use `Percent?` for absent |
| `Color` | `nvarchar(100)` | OKLCH |
| `Asset` | `varbinary(max)` | file with metadata |
| `FileSize` | `bigint` | bytes |
| `Schedule` | `varbinary(20)` | |
| `IpAddress` | `varchar(45)` | not `inet` on PostgreSQL |
| `Country` | `char(2)` | ISO 3166-1 alpha-2 |
| `UserAgent` | `varchar(512)` | normalized header |

PostgreSQL uses the same lengths (`character varying(n)`, `text`, `numeric`, `bytea`).

## Rules

- Your configuration wins over the convention, before or after `base.OnModelCreating`:
  `modelBuilder.Entity<Article>().Property(x => x.Title).HasMaxLength(100);`
- Reads never fail the query: a stored value that no longer validates reads as `Empty` (`IpAddress`, `Country`,
  `Slug`, `Url`, `Culture`), as `Transparent` (`Color`), or unchanged through `FromStorage` (`Currency`, `Title`,
  `Description`, `Url` past the limit).
  New input is still validated strictly: use `TryCreate` for user input.
- Your own converter for these types calls `X.FromStorage(value)`, not `new X(value)`.
- A struct value object is never `null`; test `HasValue`. Use `T?` (`Percent?`, `Country?`) for a nullable column.

## Switching an existing column to a value object

Keep the column as it is with explicit configuration; letting a migration convert it rewrites every row (and
`nvarchar` to `varchar` loses characters outside the code page):

```csharp
modelBuilder.Entity<Click>().Property(c => c.UserAgent).HasColumnType("nvarchar(max)");
modelBuilder.Entity<Session>().Property(s => s.UserAgent).IsUnicode();
modelBuilder.Entity<Affiliate>().Property(a => a.Commission).HasPrecision(5, 2);
```

Check with `dotnet ef migrations has-pending-model-changes`: no change should be reported for those columns.
