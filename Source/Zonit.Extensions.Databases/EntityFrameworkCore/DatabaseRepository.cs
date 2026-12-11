using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// The EF Core repository every provider shares: CRUD operations and the fluent query API over an
/// <see cref="IDbContextFactory{TContext}"/>. Derive from a provider's repository, <c>SqlServerRepository</c> or
/// <c>PostgreSqlRepository</c>, not from this class.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <remarks>
/// <para>
/// Each operation creates its own context and disposes it before returning, so a repository is safe to share between
/// concurrent callers and holds no tracked entities.
/// </para>
/// <para>
/// This class uses Entity Framework Core which requires dynamic code generation. Native AOT compilation may not work
/// correctly with all features.
/// </para>
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseRepository<TEntity> : IDatabaseRepository<TEntity>, ISoftDeleteProvider<TEntity>
    where TEntity : class
{
    private readonly IDbContextFactory<DbContext> _contextFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly IMappingService _mappingService;
    private readonly DatabaseProvider _provider;

    /// <summary>
    /// Empty service provider used when no service provider is available.
    /// </summary>
    private static readonly IServiceProvider EmptyServiceProvider = new ServiceCollection().BuildServiceProvider();

    /// <summary>
    /// Gets the DbContext factory for creating database contexts.
    /// Use this when you need direct access to create contexts in derived repositories.
    /// </summary>
    protected IDbContextFactory<DbContext> ContextFactory => _contextFactory;

    /// <summary>
    /// Creates a new database context asynchronously.
    /// This is a convenience method for derived repositories that need direct database access.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A new DbContext instance. Remember to dispose it (use await using).</returns>
    protected ValueTask<DbContext> CreateContextAsync(CancellationToken cancellationToken = default)
        => new(_contextFactory.CreateDbContextAsync(cancellationToken));

    /// <summary>
    /// Creates the repository. Only the provider packages derive from this class.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory.</param>
    /// <param name="serviceProvider">Optional service provider for extension and mapping resolution.</param>
    /// <param name="provider">The provider's translations.</param>
    internal DatabaseRepository(
        IDbContextFactory<DbContext> contextFactory,
        IServiceProvider? serviceProvider,
        DatabaseProvider provider)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _serviceProvider = serviceProvider ?? EmptyServiceProvider;
        _mappingService = serviceProvider?.GetService<IMappingService>() ?? PassThroughMappingService.Instance;
        _provider = provider;
    }

    // === QUERY ENTRY POINT ===

    /// <inheritdoc />
    public IFilterableQuery<TEntity> AsQuery()
    {
        var state = QueryState<TEntity>.Empty;
        return new DatabaseQueryBuilder<TEntity>(state, _serviceProvider, _contextFactory, _provider);
    }

    // === CREATE ===

    /// <inheritdoc />
    public async Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entry = await context.Set<TEntity>().AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entry.Entity;
    }

    /// <inheritdoc />
    public async Task<TDto> AddAsync<TDto>(TEntity entity, CancellationToken cancellationToken = default)
    {
        var added = await AddAsync(entity, cancellationToken);
        return _mappingService.Map<TDto>(added)
               ?? throw new InvalidOperationException($"Failed to map entity to {typeof(TDto).Name}");
    }

    /// <inheritdoc />
    public async Task<int> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entities);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        await context.Set<TEntity>().AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
        return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // === READ BY ID ===

    /// <inheritdoc />
    public async Task<TEntity?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Set<TEntity>().FindAsync([id], cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TEntity?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await context.Set<TEntity>().FindAsync([id], cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TDto?> GetByIdAsync<TDto>(int id, CancellationToken cancellationToken = default)
    {
        var entity = await GetByIdAsync(id, cancellationToken);
        return _mappingService.Map<TDto>(entity);
    }

    /// <inheritdoc />
    public async Task<TDto?> GetByIdAsync<TDto>(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await GetByIdAsync(id, cancellationToken);
        return _mappingService.Map<TDto>(entity);
    }

    // === UPDATE ===

    /// <inheritdoc />
    public async Task<TEntity> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Only this row: Set.Update attached the whole loaded graph, which threw when the graph held two copies of one
        // related row and overwrote related rows with the values they had when they were read.
        TrackWithOwned(context, entity, EntityState.Modified);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entity;
    }

    /// <inheritdoc />
    public async Task<TEntity?> UpdateAsync(int id, Action<TEntity> updateAction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updateAction);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await context.Set<TEntity>().FindAsync([id], cancellationToken).ConfigureAwait(false);

        if (entity is null)
            return null;

        // Find does not track when the context defaults to no tracking.
        if (context.Entry(entity).State == EntityState.Detached)
            TrackWithOwned(context, entity, EntityState.Unchanged);

        // Change tracking writes only the columns the action changed.
        updateAction(entity);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entity;
    }

    /// <inheritdoc />
    public async Task<TEntity?> UpdateAsync(Guid id, Action<TEntity> updateAction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updateAction);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await context.Set<TEntity>().FindAsync([id], cancellationToken).ConfigureAwait(false);

        if (entity is null)
            return null;

        // Find does not track when the context defaults to no tracking.
        if (context.Entry(entity).State == EntityState.Detached)
            TrackWithOwned(context, entity, EntityState.Unchanged);

        // Change tracking writes only the columns the action changed.
        updateAction(entity);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entity;
    }

    /// <inheritdoc />
    public async Task<TEntity> UpsertAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // A key that is not set yet (a generated one at its default) is a new row. Otherwise look the row up without
        // tracking it; a soft-deleted row with this key still exists and is updated (adding it would violate the
        // primary key).
        var exists = context.Entry(entity).IsKeySet
            && await FindIncludingSoftDeletedAsync(context, KeyValuesOf(context, entity), cancellationToken, tracking: false)
                .ConfigureAwait(false) is not null;

        // As UpdateAsync(entity): this row and its owned entities, nothing else of the loaded graph. Copying values onto
        // the stored row lost the changes of owned types, and adding the entity inserted every row it references.
        TrackWithOwned(context, entity, exists ? EntityState.Modified : EntityState.Added);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entity;
    }

    // === DELETE ===

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Hard delete of this row only, also of an ISoftDeletable entity; the database's delete rules handle the rows
        // that reference it. Set.Remove attached the whole loaded graph, which threw when it held two copies of one
        // related row.
        TrackWithOwned(context, entity, EntityState.Deleted);

        return await SaveDeleteAsync(context, KeyValuesOf(context, entity), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply), so
    /// a soft-deleted row is removed too.
    /// </remarks>
    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
        => DeleteByKeyAsync(id, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply), so
    /// a soft-deleted row is removed too.
    /// </remarks>
    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
        => DeleteByKeyAsync(id, cancellationToken);

    private async Task<bool> DeleteByKeyAsync(object id, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await FindIncludingSoftDeletedAsync(context, [id], cancellationToken).ConfigureAwait(false);

        if (entity is null)
            return false;

        // Hard delete, also of an ISoftDeletable entity and of a row that is already soft-deleted.
        context.Set<TEntity>().Remove(entity);

        return await SaveDeleteAsync(context, [id], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves a delete. <see langword="false"/> when the row is gone, also when it went between the lookup and the save:
    /// EF Core reports a delete that affected no row as a concurrency conflict. A conflict on a row that still exists
    /// (a concurrency token that changed) is thrown.
    /// </summary>
    private static async Task<bool> SaveDeleteAsync(DbContext context, object?[] keyValues, CancellationToken cancellationToken)
    {
        try
        {
            return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false) > 0;
        }
        catch (DbUpdateConcurrencyException)
        {
            if (await ExistsAsync(context, keyValues, cancellationToken).ConfigureAwait(false))
                throw;

            return false;
        }
    }

    // === SOFT DELETE ===
    // Explicit, so these unconstrained methods are not members of the repository class: applications call the
    // SoftDeleteAsync extensions, which compile only for an ISoftDeletable entity. The type check stays for callers of
    // the interface.

    /// <inheritdoc />
    /// <remarks>
    /// Writes only what deleting changes (DeletedAt and what <see cref="ISoftDeletable.OnSoftDelete"/> changes in the
    /// entity or its owned types), not every column with the values the entity was read with. An entity whose
    /// DeletedAt is set, or whose row is already soft-deleted (the object was read before), returns
    /// <see langword="false"/> and the row keeps its first DeletedAt, as the id overloads do; so does an entity whose
    /// row does not exist.
    /// </remarks>
    async Task<bool> ISoftDeleteProvider<TEntity>.SoftDeleteAsync(TEntity entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        EnsureSoftDeletable();

        // Stored rows are an archive: a second soft delete must not move the first DeletedAt.
        if (((ISoftDeletable)entity).DeletedAt.HasValue)
            return false;

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // The object may be older than the row: check what is stored, without tracking it.
        var stored = await FindIncludingSoftDeletedAsync(context, KeyValuesOf(context, entity), cancellationToken, tracking: false)
            .ConfigureAwait(false);
        if (stored is not ISoftDeletable storedRow || storedRow.DeletedAt.HasValue)
            return false; // Not found, or already deleted

        // Tracked as it was given, so the update writes only what deleting changes (DeletedAt and the changes of
        // OnSoftDelete), not every column with the values it had when it was read.
        TrackWithOwned(context, entity, EntityState.Unchanged);
        var softDeletable = (ISoftDeletable)entity;
        softDeletable.DeletedAt = DateTimeOffset.UtcNow;
        softDeletable.OnSoftDelete();
        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply). A
    /// row that is already soft-deleted returns <see langword="false"/> and keeps its <c>DeletedAt</c>.
    /// </remarks>
    Task<bool> ISoftDeleteProvider<TEntity>.SoftDeleteAsync(int id, CancellationToken cancellationToken)
        => SoftDeleteByKeyAsync(id, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply). A
    /// row that is already soft-deleted returns <see langword="false"/> and keeps its <c>DeletedAt</c>.
    /// </remarks>
    Task<bool> ISoftDeleteProvider<TEntity>.SoftDeleteAsync(Guid id, CancellationToken cancellationToken)
        => SoftDeleteByKeyAsync(id, cancellationToken);

    private async Task<bool> SoftDeleteByKeyAsync(object id, CancellationToken cancellationToken)
    {
        // Before the lookup: a soft delete of a type without DeletedAt is a mistake whether or not the row exists.
        EnsureSoftDeletable();

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await FindIncludingSoftDeletedAsync(context, [id], cancellationToken).ConfigureAwait(false);

        if (entity is not ISoftDeletable softDeletable)
            return false; // Not found

        if (softDeletable.DeletedAt.HasValue)
            return false; // Already deleted

        softDeletable.DeletedAt = DateTimeOffset.UtcNow;
        softDeletable.OnSoftDelete();
        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> when <typeparamref name="TEntity"/> cannot be soft-deleted.
    /// </summary>
    private static void EnsureSoftDeletable()
    {
        if (!typeof(ISoftDeletable).IsAssignableFrom(typeof(TEntity)))
        {
            throw new InvalidOperationException(
                $"SoftDeleteAsync requires {typeof(TEntity).Name} to implement {nameof(ISoftDeletable)}: it has no "
                + "DeletedAt to set. Delete it with DeleteAsync, or implement ISoftDeletable.");
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up by its primary key ignoring only the <see cref="SoftDeleteQueryFilter.Name"/> filter, so
    /// other query filters (for example a tenant filter) still apply.
    /// </remarks>
    public Task<bool> RestoreAsync(Guid id, CancellationToken cancellationToken = default)
        => RestoreByKeyAsync(id, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up by its primary key ignoring only the <see cref="SoftDeleteQueryFilter.Name"/> filter, so
    /// other query filters (for example a tenant filter) still apply.
    /// </remarks>
    public Task<bool> RestoreAsync(int id, CancellationToken cancellationToken = default)
        => RestoreByKeyAsync(id, cancellationToken);

    private async Task<bool> RestoreByKeyAsync(object id, CancellationToken cancellationToken)
    {
        if (!typeof(ISoftDeletable).IsAssignableFrom(typeof(TEntity)))
        {
            throw new InvalidOperationException(
                $"Entity {typeof(TEntity).Name} does not implement ISoftDeletable.");
        }

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await FindIncludingSoftDeletedAsync(context, [id], cancellationToken).ConfigureAwait(false);

        if (entity is not ISoftDeletable softDeletable || !softDeletable.DeletedAt.HasValue)
            return false; // Not found or not deleted

        softDeletable.DeletedAt = null;

        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <summary>
    /// Starts tracking a detached entity in <paramref name="state"/>, with the owned entities stored with it, and
    /// nothing else it references: related rows in a loaded graph are neither attached nor written.
    /// </summary>
    /// <remarks>
    /// A no-tracking read materializes a related row once per reference, so a graph can hold two objects with one key;
    /// attaching the graph (<c>Update</c>, <c>Remove</c>) then throws "another instance with the same key value is
    /// already being tracked". An owned entity without a key value yet (a new item of an owned collection) is added, as
    /// <c>Update</c> does.
    /// </remarks>
    private static void TrackWithOwned(DbContext context, TEntity entity, EntityState state)
    {
        context.ChangeTracker.TrackGraph(entity, node =>
        {
            var isRoot = node.SourceEntry is null;
            var isOwned = node.InboundNavigation is INavigation { IsOnDependent: false, ForeignKey.IsOwnership: true };

            // A node left untracked is not traversed further.
            if (!isRoot && !isOwned)
                return;

            node.Entry.State = isRoot || node.Entry.IsKeySet
                ? state
                : state == EntityState.Deleted ? EntityState.Detached : EntityState.Added;
        });
    }

    /// <summary>The primary key values of <paramref name="entity"/>, in key order.</summary>
    private static object?[] KeyValuesOf(DbContext context, TEntity entity)
    {
        var key = context.Model.FindEntityType(typeof(TEntity))?.FindPrimaryKey()
            ?? throw new InvalidOperationException($"Cannot determine primary key for entity {typeof(TEntity).Name}");

        // An untracked entry: reads the key (shadow properties included) without attaching the entity.
        var entry = context.Entry(entity);
        return [.. key.Properties.Select(p => entry.Property(p.Name).CurrentValue)];
    }

    /// <summary>
    /// Loads the entity with the given primary key values (tracked unless <paramref name="tracking"/> is
    /// <see langword="false"/>), including a soft-deleted one: only the
    /// <see cref="SoftDeleteQueryFilter.Name"/> query filter is ignored, other filters still apply.
    /// </summary>
    /// <remarks>
    /// <c>Find</c> cannot ignore a query filter, so this queries by key (<see cref="KeyEquals"/>).
    /// </remarks>
    private static Task<TEntity?> FindIncludingSoftDeletedAsync(
        DbContext context,
        object?[] keyValues,
        CancellationToken cancellationToken,
        bool tracking = true)
    {
        // Tracked even when the context defaults to no tracking: most callers change the row and save it.
        var rows = context.Set<TEntity>().IgnoreQueryFilters([SoftDeleteQueryFilter.Name]);
        return (tracking ? rows.AsTracking() : rows.AsNoTracking())
            .FirstOrDefaultAsync(KeyEquals(context, keyValues), cancellationToken);
    }

    /// <summary>Whether a row with these primary key values exists, whatever the query filters.</summary>
    private static Task<bool> ExistsAsync(DbContext context, object?[] keyValues, CancellationToken cancellationToken)
        => context.Set<TEntity>().IgnoreQueryFilters().AnyAsync(KeyEquals(context, keyValues), cancellationToken);

    /// <summary>
    /// <c>e =&gt; e.Key1 == @p1 &amp;&amp; ...</c>: the values are sent as parameters (<c>EF.Parameter</c>), so every key
    /// shares one cached query plan.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity type has no primary key.</exception>
    /// <exception cref="ArgumentException">The number or types of <paramref name="keyValues"/> do not match the
    /// primary key.</exception>
    private static Expression<Func<TEntity, bool>> KeyEquals(DbContext context, object?[] keyValues)
    {
        var key = context.Model.FindEntityType(typeof(TEntity))?.FindPrimaryKey()
            ?? throw new InvalidOperationException($"Cannot determine primary key for entity {typeof(TEntity).Name}");

        if (key.Properties.Count != keyValues.Length)
        {
            throw new ArgumentException(
                $"Entity {typeof(TEntity).Name} has {key.Properties.Count} key properties, but {keyValues.Length} values were given.",
                nameof(keyValues));
        }

        var entity = Expression.Parameter(typeof(TEntity), "e");
        Expression? body = null;

        for (var i = 0; i < keyValues.Length; i++)
        {
            var property = key.Properties[i];
            var value = keyValues[i];

            if (value is null || !property.ClrType.IsInstanceOfType(value))
            {
                throw new ArgumentException(
                    $"The key value at position {i} for entity {typeof(TEntity).Name} is of type '{value?.GetType().Name ?? "null"}', " +
                    $"which does not match the key property '{property.Name}' of type '{property.ClrType.Name}'.",
                    nameof(keyValues));
            }

            var column = Expression.Call(
                typeof(EF), nameof(EF.Property), [property.ClrType], entity, Expression.Constant(property.Name));
            var parameter = Expression.Call(
                typeof(EF), nameof(EF.Parameter), [property.ClrType], Expression.Constant(value, property.ClrType));
            var equal = Expression.Equal(column, parameter);

            body = body is null ? equal : Expression.AndAlso(body, equal);
        }

        return Expression.Lambda<Func<TEntity, bool>>(body!, entity);
    }

    // === QUERY METHODS (fluent API) ===

    /// <inheritdoc />
    public IFilterableQuery<TEntity> Where(Expression<Func<TEntity, bool>> predicate)
    {
        return AsQuery().Where(predicate);
    }

    /// <inheritdoc />
    public IIncludableQuery<TEntity, TProperty> Include<TProperty>(Expression<Func<TEntity, TProperty?>> navigationPropertyPath)
    {
        return AsQuery().Include(navigationPropertyPath);
    }

    /// <inheritdoc />
    public IIncludableQuery<TEntity, TProperty> Include<TProperty>(Expression<Func<TEntity, IEnumerable<TProperty>?>> navigationPropertyPath)
    {
        return AsQuery().Include(navigationPropertyPath);
    }

    /// <inheritdoc />
    public IFilterableQuery<TEntity> Extension(Expression<Func<TEntity, object?>> extensionExpression)
    {
        return AsQuery().Extension(extensionExpression);
    }

    /// <inheritdoc />
    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, TRelated?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => AsQuery().Extension(navigation, extensionExpression);

    /// <inheritdoc />
    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, IEnumerable<TRelated>?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => AsQuery().Extension(navigation, extensionExpression);

    /// <inheritdoc />
    public ISkippedQuery<TEntity> Skip(int count)
    {
        return AsQuery().Skip(count);
    }

    /// <inheritdoc />
    public IExecutableQuery<TEntity> Take(int count)
    {
        return AsQuery().Take(count);
    }

    /// <inheritdoc />
    public IOrderedQuery<TEntity> OrderBy<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        return AsQuery().OrderBy(keySelector);
    }

    /// <inheritdoc />
    public IOrderedQuery<TEntity> OrderByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        return AsQuery().OrderByDescending(keySelector);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default)
    {
        return AsQuery().ToListAsync(cancellationToken);
    }

    /// <summary>Removed in 11.0: use <see cref="ToListAsync(CancellationToken)"/>.</summary>
    [Obsolete("GetListAsync returned null when no rows matched. Use ToListAsync(), which returns an empty list instead, and remove '?? []' and null checks on its result.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Task<IReadOnlyList<TEntity>> GetListAsync(CancellationToken cancellationToken = default)
    {
        return ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default)
    {
        return AsQuery().GetFirstAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return AsQuery().CountAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        return AsQuery().AnyAsync(cancellationToken);
    }
}
