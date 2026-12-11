---
description: "Extension properties: IDatabaseExtension<T> fills an unmapped property from another service by its {Property}Id, one InitializeManyAsync call per page, also on included related entities."
globs: "**/*Extension.cs"
---

# Extension properties

An extension property is a class-typed property that EF Core does not map (`User`), next to a `Guid`/`Guid?` id
column named after it (`UserId`). `DatabaseContextBase` ignores it in the model; `.Extension(...)` fills it after the
read from an `IDatabaseExtension<T>`.

```csharp
public class UserExtension(IUserApi users) : IDatabaseExtension<UserModel>
{
    public Task<UserModel?> InitializeAsync(Guid id, CancellationToken ct = default)
        => users.GetAsync(id, ct);

    // Optional but recommended: one request for the whole page. Leave unknown ids out.
    public async Task<IReadOnlyDictionary<Guid, UserModel>> InitializeManyAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
        => (await users.GetManyAsync(ids, ct)).ToDictionary(u => u.Id);
}

builder.Services.AddDatabaseExtension<UserModel, UserExtension>();

var blogs = await repo.Extension(x => x.User).Where(x => x.IsPublished).ToListAsync();
```

- One DI scope and one `InitializeManyAsync` call per `.Extension(...)` per read, with the distinct ids. Without an
  override, `InitializeManyAsync` calls `InitializeAsync` once per id.
- A row whose property is already set, or whose id is `null`/`Guid.Empty`, is skipped.
- Works on every read: `GetAsync`, `GetFirstAsync`, `ToListAsync`, pages.

## On included related entities

Name the navigation, then the property. Every navigation on the path must be loaded by `Include`/`ThenInclude`.

```csharp
var org = await repo
    .Include(x => x.Teams).ThenInclude(t => t.Members)
    .Include(x => x.Field)
    .Extension(x => x.Field, f => f.Curator)                              // single navigation
    .Extension(x => x.Teams, t => t.Stats)                                // each team
    .Extension(x => x.Teams.SelectMany(t => t.Members), m => m.Profile)   // each member of each team
    .Where(x => x.Id == id)
    .GetFirstAsync();
```

Paths: `x => x.Post.Blog`, `x => x.Teams`, `x => x.Team.Members`, `x => x.Teams.Select(t => t.Lead)`,
`x => x.Teams.SelectMany(t => t.Members)`.

## Failures

The read throws `InvalidOperationException` (never a silent `null`) when: no `IDatabaseExtension<T>` is registered for
the property type, the expression is not a property of the entity, there is no `Guid` `{Property}Id`, or a navigation
on the path is not included (the message names the `Include` to add).
