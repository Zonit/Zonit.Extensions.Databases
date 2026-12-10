using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// SQL Server implementation of the database repository.
/// Provides CRUD operations and fluent query building for Entity Framework Core.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <remarks>
/// This class uses Entity Framework Core which requires dynamic code generation.
/// Native AOT compilation may not work correctly with all features.
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public class SqlServerRepository<TEntity> : IDatabaseRepository<TEntity>
    where TEntity : class
{
    private readonly IDbContextFactory<DbContext> _contextFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly IMappingService _mappingService;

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
    /// Creates a new SQL Server repository.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory.</param>
    /// <param name="serviceProvider">Optional service provider for extension resolution.</param>
    public SqlServerRepository(IDbContextFactory<DbContext> contextFactory, IServiceProvider? serviceProvider = null)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _serviceProvider = serviceProvider ?? EmptyServiceProvider;
        _mappingService = serviceProvider?.GetService<IMappingService>() ?? PassThroughMappingService.Instance;
    }

    /// <summary>
    /// Creates a new SQL Server repository with an adapter factory.
    /// This is used internally by derived classes with specific DbContext types.
    /// </summary>
    protected SqlServerRepository(
        IDbContextFactory<DbContext> contextFactory,
        IServiceProvider? serviceProvider,
        bool _)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _serviceProvider = serviceProvider ?? EmptyServiceProvider;
        _mappingService = serviceProvider?.GetService<IMappingService>() ?? PassThroughMappingService.Instance;
    }

    // === QUERY ENTRY POINT ===

    /// <inheritdoc />
    public IFilterableQuery<TEntity> AsQuery()
    {
        var state = QueryState<TEntity>.Empty;
        return new SqlServerQueryBuilder<TEntity>(state, _serviceProvider, _contextFactory);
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

        context.Set<TEntity>().Update(entity);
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

        updateAction(entity);
        context.Entry(entity).State = EntityState.Modified;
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

        updateAction(entity);
        context.Entry(entity).State = EntityState.Modified;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return entity;
    }

    /// <inheritdoc />
    public async Task<TEntity> UpsertAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Get primary key values
        var keyValues = context.Model.FindEntityType(typeof(TEntity))?
            .FindPrimaryKey()?
            .Properties
            .Select(p => p.PropertyInfo?.GetValue(entity))
            .ToArray();

        if (keyValues is null || keyValues.Length == 0)
            throw new InvalidOperationException($"Cannot determine primary key for entity {typeof(TEntity).Name}");

        // A soft-deleted row with this key still exists: update it (adding would violate the primary key).
        var existing = await FindIncludingSoftDeletedAsync(context, keyValues, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            context.Entry(existing).CurrentValues.SetValues(entity);
        }
        else
        {
            await context.Set<TEntity>().AddAsync(entity, cancellationToken).ConfigureAwait(false);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return entity;
    }

    // === DELETE ===

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(TEntity entity, bool forceDelete = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Soft delete if entity supports it and forceDelete is false
        if (!forceDelete && entity is ISoftDeletable softDeletable)
        {
            softDeletable.DeletedAt = DateTimeOffset.UtcNow;
            softDeletable.OnSoftDelete();
            context.Entry(entity).State = EntityState.Modified;
            var softAffected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return softAffected > 0;
        }

        // Hard delete
        context.Set<TEntity>().Remove(entity);
        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply), so
    /// <paramref name="forceDelete"/> also removes a soft-deleted row. A soft delete of a row that is already
    /// soft-deleted returns <see langword="false"/> and keeps its <c>DeletedAt</c>.
    /// </remarks>
    public Task<bool> DeleteAsync(int id, bool forceDelete = false, CancellationToken cancellationToken = default)
        => DeleteByKeyAsync(id, forceDelete, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// The row is looked up ignoring the <see cref="SoftDeleteQueryFilter.Name"/> filter (other query filters apply), so
    /// <paramref name="forceDelete"/> also removes a soft-deleted row. A soft delete of a row that is already
    /// soft-deleted returns <see langword="false"/> and keeps its <c>DeletedAt</c>.
    /// </remarks>
    public Task<bool> DeleteAsync(Guid id, bool forceDelete = false, CancellationToken cancellationToken = default)
        => DeleteByKeyAsync(id, forceDelete, cancellationToken);

    private async Task<bool> DeleteByKeyAsync(object id, bool forceDelete, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        var entity = await FindIncludingSoftDeletedAsync(context, [id], cancellationToken).ConfigureAwait(false);

        if (entity is null)
            return false;

        // Soft delete if entity supports it and forceDelete is false
        if (!forceDelete && entity is ISoftDeletable softDeletable)
        {
            if (softDeletable.DeletedAt.HasValue)
                return false; // Already deleted

            softDeletable.DeletedAt = DateTimeOffset.UtcNow;
            softDeletable.OnSoftDelete();
            context.Entry(entity).State = EntityState.Modified;
            var softAffected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return softAffected > 0;
        }

        // Hard delete
        context.Set<TEntity>().Remove(entity);
        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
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
        context.Entry(entity).State = EntityState.Modified;

        var affected = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return affected > 0;
    }

    /// <summary>
    /// Loads (tracked) the entity with the given primary key values, including a soft-deleted one: only the
    /// <see cref="SoftDeleteQueryFilter.Name"/> query filter is ignored, other filters still apply.
    /// </summary>
    /// <remarks>
    /// <c>Find</c> cannot ignore a query filter, so this queries by key; the values are sent as parameters
    /// (<c>EF.Parameter</c>), so every key shares one cached query plan.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The entity type has no primary key.</exception>
    /// <exception cref="ArgumentException">The number or types of <paramref name="keyValues"/> do not match the
    /// primary key.</exception>
    private static Task<TEntity?> FindIncludingSoftDeletedAsync(
        DbContext context,
        object?[] keyValues,
        CancellationToken cancellationToken)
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

        return context.Set<TEntity>()
            .IgnoreQueryFilters([SoftDeleteQueryFilter.Name])
            .FirstOrDefaultAsync(Expression.Lambda<Func<TEntity, bool>>(body!, entity), cancellationToken);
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
