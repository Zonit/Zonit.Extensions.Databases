using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Wrapper that provides ThenInclude support by delegating to the underlying query builder.
/// </summary>
/// <remarks>
/// ThenInclude never changes this query: it returns a new wrapper over a builder with a new state
/// (see <see cref="QueryBuilderBase{TEntity}.WithThenInclude{TNext}"/>).
/// </remarks>
/// <typeparam name="TEntity">The root entity type.</typeparam>
/// <typeparam name="TProperty">The type of the included property.</typeparam>
internal sealed class IncludableQueryWrapper<TEntity, TProperty>
    : IIncludableQuery<TEntity, TProperty>, ISoftDeleteRangeProvider<TEntity>, IFullTextQuery<TEntity>
    where TEntity : class
{
    private readonly QueryBuilderBase<TEntity> _queryBuilder;

    /// <summary>
    /// The include nodes from a root in the builder's state down to the current one.
    /// </summary>
    private readonly IReadOnlyList<IncludeInfo> _path;

    /// <summary>
    /// Creates a new includable query wrapper for a root include of the builder's state.
    /// </summary>
    public IncludableQueryWrapper(QueryBuilderBase<TEntity> queryBuilder, IncludeInfo currentInclude)
        : this(queryBuilder, [currentInclude])
    {
    }

    /// <summary>
    /// Creates a new includable query wrapper for the last node of <paramref name="path"/>.
    /// </summary>
    public IncludableQueryWrapper(QueryBuilderBase<TEntity> queryBuilder, IReadOnlyList<IncludeInfo> path)
    {
        _queryBuilder = queryBuilder;
        _path = path;
    }

    /// <inheritdoc />
    public IFilterableQuery<TEntity> WithFullText(FullTextFilter filter) => _queryBuilder.WithFullText(filter);

    // === IIncludableQuery (ThenInclude support) ===

    public IIncludableQuery<TEntity, TNext> ThenInclude<TNext>(
        Expression<Func<TProperty, TNext?>> navigationPropertyPath)
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        var thenInclude = new IncludeInfo
        {
            Expression = navigationPropertyPath,
            EntityType = typeof(TProperty),
            PropertyType = typeof(TNext),
            IsCollection = false
        };

        return _queryBuilder.WithThenInclude<TNext>(_path, thenInclude);
    }

    public IIncludableQuery<TEntity, TNext> ThenInclude<TNext>(
        Expression<Func<TProperty, IEnumerable<TNext>?>> navigationPropertyPath)
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        var thenInclude = new IncludeInfo
        {
            Expression = navigationPropertyPath,
            EntityType = typeof(TProperty),
            PropertyType = typeof(TNext),
            IsCollection = true
        };

        return _queryBuilder.WithThenInclude<TNext>(_path, thenInclude);
    }

    // === IThenIncludableQuery (ThenInclude on the elements of a collection) ===

    public IIncludableQuery<TEntity, TNext> ThenIncludeElement<TElement, TNext>(
        Expression<Func<TElement, TNext?>> navigationPropertyPath)
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        var thenInclude = new IncludeInfo
        {
            Expression = navigationPropertyPath,
            EntityType = typeof(TElement),
            PropertyType = typeof(TNext),
            IsCollection = false
        };

        return _queryBuilder.WithThenInclude<TNext>(_path, thenInclude);
    }

    // === IFilterableQuery (delegates to underlying builder) ===

    public IFilterableQuery<TEntity> Where(Expression<Func<TEntity, bool>> predicate)
        => _queryBuilder.Where(predicate);

    public IFilterableQuery<TEntity> WhereFullText(
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm)
        => _queryBuilder.WhereFullText(propertySelector, searchTerm);

    public IFilterableQuery<TEntity> WhereFreeText(
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm)
        => _queryBuilder.WhereFreeText(propertySelector, searchTerm);

    public IIncludableQuery<TEntity, T> Include<T>(
        Expression<Func<TEntity, T?>> navigationPropertyPath)
        => _queryBuilder.Include(navigationPropertyPath);

    public IIncludableQuery<TEntity, T> Include<T>(
        Expression<Func<TEntity, IEnumerable<T>?>> navigationPropertyPath)
        => _queryBuilder.Include(navigationPropertyPath);

    public IFilterableQuery<TEntity> Extension(Expression<Func<TEntity, object?>> extensionExpression)
        => _queryBuilder.Extension(extensionExpression);

    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, TRelated?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => _queryBuilder.Extension(navigation, extensionExpression);

    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, IEnumerable<TRelated>?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => _queryBuilder.Extension(navigation, extensionExpression);

    public IFilterableQuery<TEntity> Select(Expression<Func<TEntity, TEntity>> selector)
        => _queryBuilder.Select(selector);

    public IFilterableQuery<TEntity> AsSingleQuery()
        => _queryBuilder.AsSingleQuery();

    public IFilterableQuery<TEntity> AsSplitQuery()
        => _queryBuilder.AsSplitQuery();

    public IFilterableQuery<TEntity> WithDeleted()
        => _queryBuilder.WithDeleted();

    public IFilterableQuery<TEntity> OnlyDeleted()
        => _queryBuilder.OnlyDeleted();

    // === IOrderableQuery (delegates to underlying builder) ===

    public IOrderedQuery<TEntity> OrderBy<TKey>(Expression<Func<TEntity, TKey>> keySelector)
        => _queryBuilder.OrderBy(keySelector);

    public IOrderedQuery<TEntity> OrderByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector)
        => _queryBuilder.OrderByDescending(keySelector);

    // === IPageableQuery (delegates to underlying builder) ===

    public ISkippedQuery<TEntity> Skip(int count)
        => _queryBuilder.Skip(count);

    public IExecutableQuery<TEntity> Take(int count)
        => ((IPageableQuery<TEntity>)_queryBuilder).Take(count);

    // === IExecutableQuery (delegates to underlying builder) ===

    public Task<TEntity?> GetAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.GetAsync(cancellationToken);

    public Task<TDto?> GetAsync<TDto>(CancellationToken cancellationToken = default)
        => _queryBuilder.GetAsync<TDto>(cancellationToken);

    public Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.GetFirstAsync(cancellationToken);

    public Task<TDto?> GetFirstAsync<TDto>(CancellationToken cancellationToken = default)
        => _queryBuilder.GetFirstAsync<TDto>(cancellationToken);

    public Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.ToListAsync(cancellationToken);

    public Task<IReadOnlyList<TDto>> ToListAsync<TDto>(CancellationToken cancellationToken = default)
        => _queryBuilder.ToListAsync<TDto>(cancellationToken);

    public Task<IReadOnlyList<TResult>> ToListAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        CancellationToken cancellationToken = default)
        => _queryBuilder.ToListAsync(selector, cancellationToken);

    public Task<bool> AnyAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.AnyAsync(cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.CountAsync(cancellationToken);

    public Task<int> UpdateRangeAsync(Action<TEntity> updateAction, CancellationToken cancellationToken = default)
        => _queryBuilder.UpdateRangeAsync(updateAction, cancellationToken);

    public Task<int> DeleteRangeAsync(CancellationToken cancellationToken = default)
        => _queryBuilder.DeleteRangeAsync(cancellationToken);

    // === ISoftDeleteRangeProvider (delegates to underlying builder, which checks the entity type) ===

    Task<int> ISoftDeleteRangeProvider<TEntity>.SoftDeleteRangeAsync(CancellationToken cancellationToken)
        => ((ISoftDeleteRangeProvider<TEntity>)_queryBuilder).SoftDeleteRangeAsync(cancellationToken);
}
