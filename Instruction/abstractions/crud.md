---
description: "Writes: AddAsync, UpdateAsync by id with an action or with the whole entity, UpsertAsync, DeleteAsync (always removes the row), SoftDeleteAsync/RestoreAsync for ISoftDeletable, and bulk UpdateRangeAsync/DeleteRangeAsync/SoftDeleteRangeAsync."
---

# Create, update, delete

```csharp
Blog created = await repo.AddAsync(new Blog { Title = new Title("Hello") });  // returns the saved entity
int added    = await repo.AddRangeAsync(blogs);

Blog? updated = await repo.UpdateAsync(id, b => b.Title = new Title("New"));   // null if no such row
Blog saved    = await repo.UpdateAsync(blog);                                  // writes every column of this row
Blog upserted = await repo.UpsertAsync(blog);                                  // insert or overwrite by key

bool removed  = await repo.DeleteAsync(id);                                    // false if no such row
```

## Update

- Prefer `UpdateAsync(id, action)`: it loads the row tracked and writes only the columns the action changed, so a
  concurrent change to another column survives.
- `UpdateAsync(entity)` writes all columns with the object's current values, and its owned types. Related entities on
  the object (a loaded `Include`) are neither written nor attached: save them through their own repository.

## Delete and soft delete

`DeleteAsync`/`DeleteRangeAsync` always remove rows, also of `ISoftDeletable` entities. Rows that reference them follow
the database's delete rule (cascade, set null, or an error). To keep the row, soft-delete it:

```csharp
public class Blog : ISoftDeletable
{
    public Guid Id { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }     // required by ISoftDeletable
    public void OnSoftDelete() { /* optional: clear or mark other columns */ }
}

bool marked   = await repo.SoftDeleteAsync(id);        // sets DeletedAt, calls OnSoftDelete; false if missing or already deleted
bool restored = await repo.RestoreAsync(id);           // clears DeletedAt
```

- `SoftDeleteAsync`/`SoftDeleteRangeAsync` and `RestoreAsync` are extension methods that compile only for
  `ISoftDeletable` entities (CS0311 otherwise). They work on your own repository interface, and the range methods
  after `Where`/`OrderBy`/`Skip`/`Take`.
- A second soft delete keeps the first `DeletedAt` and returns `false`.
- 1.1.x `DeleteAsync(x)` soft-deleted `ISoftDeletable` rows and `DeleteAsync(x, forceDelete: true)` removed them. In
  11.x `DeleteAsync(x)` removes the row: write `SoftDeleteAsync(x)` where the row must stay.
- Moq: a mock of `IBlogRepository` needs `mock.As<ISoftDeleteProvider<Blog>>()` for `SoftDeleteAsync` and
  `RestoreAsync`.

## Bulk

Bulk operations affect exactly the rows a read of the same query returns, ordering and paging included.

```csharp
int deleted  = await repo.Where(x => x.Created < cutoff).DeleteRangeAsync();               // one DELETE, no load
int trimmed  = await repo.OrderByDescending(x => x.Created).Skip(100).DeleteRangeAsync();  // keep the 100 newest
int changed  = await repo.Where(x => x.IsDraft).OrderBy(x => x.Created).Take(50)
                         .UpdateRangeAsync(x => x.IsArchived = true);                      // 0 if nothing changed
int softened = await repo.Where(x => x.IsSpam).SoftDeleteRangeAsync();
int purged   = await repo.AsQuery().OnlyDeleted().Where(x => x.DeletedAt < cutoff).DeleteRangeAsync();
```

- `UpdateRangeAsync` loads the rows, runs the action, writes only changed columns of changed rows, returns that count
  (`int`, never null).
- `DeleteRangeAsync` bypasses the soft-delete filter: soft-deleted rows matching the filter are removed too and count
  for `Skip`/`Take`. Add `OnlyDeleted()` or a `DeletedAt` condition to be explicit.
- `SoftDeleteRangeAsync` selects like a read (soft-deleted rows hidden), marks the rows not deleted yet, returns how
  many.

## Which rows each method sees

| Method | Soft-deleted rows |
|---|---|
| reads, `GetByIdAsync`, `UpdateAsync(id, ...)`, `UpdateRangeAsync`, `SoftDeleteRangeAsync` | hidden (`WithDeleted()`/`OnlyDeleted()` on fluent reads) |
| `RestoreAsync`, `DeleteAsync(id)` | found |
| `SoftDeleteAsync(id)` | found; returns `false`, keeps `DeletedAt` |
| `UpsertAsync` | found and overwritten, `DeletedAt` included |
| `DeleteRangeAsync` | deleted with the rest |

Other query filters (a tenant filter) always apply, also where soft-deleted rows are found.
