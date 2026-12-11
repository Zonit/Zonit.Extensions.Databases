using System.ComponentModel;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Main repository interface providing CRUD operations and query building.
/// Use AsQuery() to start building complex queries with fluent API.
/// </summary>
/// <typeparam name="TEntity">The entity type managed by this repository.</typeparam>
public interface IDatabaseRepository<TEntity> where TEntity : class
{
    // === QUERY ENTRY POINT ===

    /// <summary>
    /// Starts building a query with fluent API.
    /// Use this for complex queries with Where, Include, OrderBy, Skip, Take chains.
    /// </summary>
    /// <returns>Filterable query builder.</returns>
    IFilterableQuery<TEntity> AsQuery();

    // === CREATE ===

    /// <summary>
    /// Adds a new entity to the database.
    /// </summary>
    /// <param name="entity">The entity to add.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The added entity with generated values (Id, etc.).</returns>
    Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a new entity and returns it as a DTO.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="entity">The entity to add.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The added entity mapped to DTO.</returns>
    Task<TDto> AddAsync<TDto>(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds multiple entities to the database.
    /// </summary>
    /// <param name="entities">The entities to add.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of entities added.</returns>
    Task<int> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default);

    // === READ BY ID ===

    /// <summary>
    /// Gets an entity by its integer primary key.
    /// </summary>
    /// <param name="id">The primary key value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entity or null if not found (or soft-deleted, while the soft-delete query filter applies).</returns>
    Task<TEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets an entity by its GUID primary key.
    /// </summary>
    /// <param name="id">The primary key value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entity or null if not found (or soft-deleted, while the soft-delete query filter applies).</returns>
    Task<TEntity?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets an entity by its integer primary key and maps to DTO.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="id">The primary key value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The DTO or null if not found.</returns>
    Task<TDto?> GetByIdAsync<TDto>(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets an entity by its GUID primary key and maps to DTO.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="id">The primary key value.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The DTO or null if not found.</returns>
    Task<TDto?> GetByIdAsync<TDto>(Guid id, CancellationToken cancellationToken = default);

    // === UPDATE ===

    /// <summary>
    /// Updates an existing entity: every column of its row, with the values it has now.
    /// </summary>
    /// <remarks>
    /// Only this row and its owned types are written (a new item of an owned collection is inserted; one removed from it
    /// stays, as this reads nothing). Entities it references, such as a loaded <c>Include</c>, are neither written nor
    /// attached, so a graph that holds two copies of one related row saves too. Before 11.0 the whole graph was attached and written. To change some columns
    /// without overwriting the others, use <see cref="UpdateAsync(Guid, Action{TEntity}, CancellationToken)"/>.
    /// </remarks>
    /// <param name="entity">The entity to update.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated entity.</returns>
    Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an entity by its integer ID using an update action.
    /// </summary>
    /// <remarks>
    /// Loads the row, runs the action and writes only the columns the action changed, so a concurrent change to
    /// another column is kept. A soft-deleted row is not found.
    /// </remarks>
    /// <param name="id">The entity ID.</param>
    /// <param name="updateAction">Action to apply updates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated entity or null if not found.</returns>
    Task<TEntity?> UpdateAsync(int id, Action<TEntity> updateAction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an entity by its GUID ID using an update action.
    /// </summary>
    /// <remarks>
    /// Loads the row, runs the action and writes only the columns the action changed, so a concurrent change to
    /// another column is kept. A soft-deleted row is not found.
    /// </remarks>
    /// <param name="id">The entity ID.</param>
    /// <param name="updateAction">Action to apply updates.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated entity or null if not found.</returns>
    Task<TEntity?> UpdateAsync(Guid id, Action<TEntity> updateAction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates an entity (upsert).
    /// If the entity exists by primary key, it's updated. Otherwise, it's inserted.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Writes as <see cref="UpdateAsync(TEntity, CancellationToken)"/> does: this row and its owned types (a new item of
    /// an owned collection is inserted), nothing it references. A new row is inserted alone too: a loaded navigation is
    /// neither inserted nor attached.
    /// </para>
    /// <para>
    /// A soft-deleted row with the same key counts as existing: it is overwritten with all values of
    /// <paramref name="entity"/>, including <c>DeletedAt</c> (so a <see langword="null"/> one restores it).
    /// </para>
    /// </remarks>
    /// <param name="entity">The entity to upsert.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The upserted entity.</returns>
    Task<TEntity> UpsertAsync(TEntity entity, CancellationToken cancellationToken = default);

    // === DELETE ===
    // A delete removes the row, whatever the entity implements. To mark an ISoftDeletable entity deleted instead, use
    // SoftDeleteAsync (SoftDeleteExtensions), which does not compile for other entities.

    /// <summary>
    /// Deletes an entity: removes its row, also for an <see cref="ISoftDeletable"/> entity.
    /// </summary>
    /// <remarks>
    /// Removes this row and its owned types; rows that reference it follow the database's delete rule (cascade, set null
    /// or an error). Entities it references are not attached, so a loaded graph that holds two copies of one row deletes
    /// too. To mark an <see cref="ISoftDeletable"/> entity deleted and keep the row, use
    /// <see cref="SoftDeleteExtensions.SoftDeleteAsync{TEntity}(IDatabaseRepository{TEntity}, TEntity, CancellationToken)"/>.
    /// Up to 1.1.x this soft-deleted an <see cref="ISoftDeletable"/> entity unless the call passed <c>forceDelete: true</c>.
    /// </remarks>
    /// <param name="entity">The entity to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// True if the entity was deleted; false if its row does not exist. A row whose concurrency token changed since the
    /// entity was read still throws EF Core's <c>DbUpdateConcurrencyException</c>.
    /// </returns>
    Task<bool> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an entity by its integer ID: removes its row, also for an <see cref="ISoftDeletable"/> entity.
    /// </summary>
    /// <remarks>
    /// A soft-deleted row is found too, so this removes it. To mark the row deleted instead, use
    /// <see cref="SoftDeleteExtensions.SoftDeleteAsync{TEntity}(IDatabaseRepository{TEntity}, int, CancellationToken)"/>.
    /// </remarks>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was deleted; false if it does not exist.</returns>
    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes an entity by its GUID ID: removes its row, also for an <see cref="ISoftDeletable"/> entity.
    /// </summary>
    /// <remarks>
    /// A soft-deleted row is found too, so this removes it. To mark the row deleted instead, use
    /// <see cref="SoftDeleteExtensions.SoftDeleteAsync{TEntity}(IDatabaseRepository{TEntity}, Guid, CancellationToken)"/>.
    /// </remarks>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was deleted; false if it does not exist.</returns>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    // === RESTORE ===

    /// <summary>
    /// Restores a soft-deleted entity by clearing DeletedAt timestamp.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was restored; false if it does not exist or is not deleted.</returns>
    /// <exception cref="InvalidOperationException">The entity does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> RestoreAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores a soft-deleted entity by clearing DeletedAt timestamp.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was restored; false if it does not exist or is not deleted.</returns>
    /// <exception cref="InvalidOperationException">The entity does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> RestoreAsync(int id, CancellationToken cancellationToken = default);

    // === QUERY METHODS (fluent API) ===

    /// <summary>
    /// Filters entities by a predicate.
    /// </summary>
    /// <param name="predicate">The filter expression.</param>
    /// <returns>Filterable query for chaining.</returns>
    IFilterableQuery<TEntity> Where(Expression<Func<TEntity, bool>> predicate);

    /// <summary>
    /// Includes a navigation property for eager loading.
    /// </summary>
    /// <typeparam name="TProperty">The property type.</typeparam>
    /// <param name="navigationPropertyPath">The navigation property expression.</param>
    /// <returns>Includable query for ThenInclude chaining.</returns>
    IIncludableQuery<TEntity, TProperty> Include<TProperty>(Expression<Func<TEntity, TProperty?>> navigationPropertyPath);

    /// <summary>
    /// Includes a collection navigation property for eager loading.
    /// </summary>
    /// <typeparam name="TProperty">The collection element type.</typeparam>
    /// <param name="navigationPropertyPath">The navigation property expression.</param>
    /// <returns>Includable query for ThenInclude chaining.</returns>
    IIncludableQuery<TEntity, TProperty> Include<TProperty>(Expression<Func<TEntity, IEnumerable<TProperty>?>> navigationPropertyPath);

    /// <summary>
    /// Lazy-loads related data from external service via IDatabaseExtension.
    /// Used for loading data from external APIs, microservices, etc.
    /// </summary>
    /// <param name="extensionExpression">Expression to select the extension property.</param>
    /// <returns>Filterable query for further chaining.</returns>
    IFilterableQuery<TEntity> Extension(Expression<Func<TEntity, object?>> extensionExpression);

    /// <summary>
    /// Loads an extension property (see <see cref="Extension(Expression{Func{TEntity, object}})"/>) of the related
    /// entity a single navigation points to, for example the <c>Manager</c> of each row's <c>Team</c>:
    /// <c>.Include(x =&gt; x.Team).Extension(x =&gt; x.Team, team =&gt; team.Manager)</c>.
    /// </summary>
    /// <remarks>
    /// The navigation is a path of properties: <c>x =&gt; x.Team</c>, <c>x =&gt; x.Post.Blog</c>, or through collections
    /// <c>x =&gt; x.Teams.Select(t =&gt; t.Lead)</c>. Every navigation on it must be loaded with <c>Include</c>/
    /// <c>ThenInclude</c> (owned and auto-included ones always are); otherwise the read throws
    /// <see cref="InvalidOperationException"/>. The related entities of all rows are loaded with one
    /// <c>InitializeManyAsync</c> call, as the rows themselves are.
    /// </remarks>
    /// <typeparam name="TRelated">The related entity type.</typeparam>
    /// <param name="navigation">The path to the related entity.</param>
    /// <param name="extensionExpression">The extension property of the related entity.</param>
    /// <returns>Filterable query for further chaining.</returns>
    IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, TRelated?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class;

    /// <summary>
    /// Loads an extension property (see <see cref="Extension(Expression{Func{TEntity, object}})"/>) of every related
    /// entity in a collection navigation, for example the <c>Stats</c> of each row's <c>Teams</c>:
    /// <c>.Include(x =&gt; x.Teams).Extension(x =&gt; x.Teams, team =&gt; team.Stats)</c>.
    /// </summary>
    /// <remarks>
    /// The navigation is a path of properties ending in a collection: <c>x =&gt; x.Teams</c>, <c>x =&gt; x.Team.Members</c>,
    /// or <c>x =&gt; x.Teams.SelectMany(t =&gt; t.Members)</c>. Every navigation on it must be loaded with <c>Include</c>/
    /// <c>ThenInclude</c> (owned and auto-included ones always are); otherwise the read throws
    /// <see cref="InvalidOperationException"/>. The related entities of all rows are loaded with one
    /// <c>InitializeManyAsync</c> call, as the rows themselves are.
    /// </remarks>
    /// <typeparam name="TRelated">The element type of the collection.</typeparam>
    /// <param name="navigation">The path to the collection.</param>
    /// <param name="extensionExpression">The extension property of each element.</param>
    /// <returns>Filterable query for further chaining.</returns>
    IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, IEnumerable<TRelated>?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class;

    /// <summary>
    /// Skips a specified number of entities.
    /// </summary>
    /// <param name="count">Number of entities to skip.</param>
    /// <returns>Skipped query (can only call Take after this).</returns>
    ISkippedQuery<TEntity> Skip(int count);

    /// <summary>
    /// Takes a specified number of entities.
    /// </summary>
    /// <param name="count">
    /// Number of entities to take. Zero is allowed and gives an empty result, the same as a query that matches no rows
    /// (for example <c>ToListAsync</c> returns an empty list and <c>CountAsync</c> returns 0); the database is
    /// not queried.
    /// </param>
    /// <returns>Executable query.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    IExecutableQuery<TEntity> Take(int count);

    /// <summary>
    /// Orders entities by a key in ascending order.
    /// </summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>Ordered query for ThenBy chaining.</returns>
    IOrderedQuery<TEntity> OrderBy<TKey>(Expression<Func<TEntity, TKey>> keySelector);

    /// <summary>
    /// Orders entities by a key in descending order.
    /// </summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <param name="keySelector">The key selector expression.</param>
    /// <returns>Ordered query for ThenBy chaining.</returns>
    IOrderedQuery<TEntity> OrderByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector);

    /// <summary>
    /// Gets all entities as a list.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All entities; an empty list, never <see langword="null"/>, when there are none.</returns>
    Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default);

    /// <summary>Removed in 11.0: use <see cref="ToListAsync(CancellationToken)"/>.</summary>
    [Obsolete("GetListAsync returned null when no rows matched. Use ToListAsync(), which returns an empty list instead, and remove '?? []' and null checks on its result.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<IReadOnlyList<TEntity>> GetListAsync(CancellationToken cancellationToken = default)
        => ToListAsync(cancellationToken);

    /// <summary>
    /// Gets the first entity.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>First entity or null if not found.</returns>
    Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts all entities.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Total count of entities.</returns>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks if any entities exist.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if at least one entity exists.</returns>
    Task<bool> AnyAsync(CancellationToken cancellationToken = default);
}
