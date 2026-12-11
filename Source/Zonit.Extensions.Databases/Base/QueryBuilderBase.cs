using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Abstract base class for query builders.
/// Implements all query interfaces and delegates execution to derived classes.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
internal abstract class QueryBuilderBase<TEntity> :
    IFilterableQuery<TEntity>,
    IOrderableQuery<TEntity>,
    IOrderedQuery<TEntity>,
    IPageableQuery<TEntity>,
    ISkippedQuery<TEntity>,
    IExecutableQuery<TEntity>,
    ISoftDeleteRangeProvider<TEntity>,
    IFullTextQuery<TEntity>
    where TEntity : class
{
    /// <summary>
    /// The immutable query state.
    /// </summary>
    protected QueryState<TEntity> State { get; }

    /// <summary>
    /// Service provider for resolving dependencies (extensions, mappers).
    /// </summary>
    protected IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// Mapping service for entity to DTO mapping.
    /// </summary>
    protected IMappingService MappingService { get; }

    /// <summary>
    /// Creates a new query builder with initial state.
    /// </summary>
    protected QueryBuilderBase(QueryState<TEntity> state, IServiceProvider serviceProvider)
    {
        State = state;
        ServiceProvider = serviceProvider;
        MappingService = serviceProvider.GetService<IMappingService>() ?? PassThroughMappingService.Instance;
    }

    /// <summary>
    /// Creates a new query builder instance with the specified state.
    /// Must be implemented by derived classes to return correct type.
    /// </summary>
    protected abstract QueryBuilderBase<TEntity> CreateWithState(QueryState<TEntity> state);

    /// <summary>
    /// Creates an includable query wrapper for ThenInclude support.
    /// Uses IncludableQueryWrapper which delegates back to this query builder.
    /// </summary>
    protected IIncludableQuery<TEntity, TProperty> CreateIncludable<TProperty>(
        QueryState<TEntity> state,
        IncludeInfo currentInclude)
    {
        var builder = CreateWithState(state);
        return new IncludableQueryWrapper<TEntity, TProperty>(builder, currentInclude);
    }

    /// <summary>
    /// Returns a new includable query whose state has <paramref name="thenInclude"/> added under the last node of
    /// <paramref name="path"/>.
    /// </summary>
    /// <remarks>
    /// Copy-on-write, like the other builder methods: the nodes on <paramref name="path"/> may be shared with other
    /// queries built from the same base, so they are copied (each copy keeps its other children) instead of changed,
    /// and the copied root replaces the original in a new <see cref="QueryState{TEntity}"/>.
    /// </remarks>
    /// <param name="path">The include nodes from a root in <see cref="QueryState{TEntity}.Includes"/> down to the node to extend.</param>
    /// <param name="thenInclude">The new node.</param>
    internal IIncludableQuery<TEntity, TNext> WithThenInclude<TNext>(IReadOnlyList<IncludeInfo> path, IncludeInfo thenInclude)
    {
        var newPath = new IncludeInfo[path.Count + 1];
        newPath[path.Count] = thenInclude;

        for (var i = path.Count - 1; i >= 0; i--)
        {
            var original = path[i];
            var originalChild = i + 1 < path.Count ? path[i + 1] : null;
            var copy = original.CopyWithoutThenIncludes();

            foreach (var child in original.ThenIncludes)
            {
                copy.ThenIncludes.Add(ReferenceEquals(child, originalChild) ? newPath[i + 1] : child);
            }

            if (originalChild is null)
            {
                copy.ThenIncludes.Add(thenInclude);
            }

            newPath[i] = copy;
        }

        var newState = State.WithReplacedInclude(path[0], newPath[0]);
        return new IncludableQueryWrapper<TEntity, TNext>(CreateWithState(newState), newPath);
    }

    // === IFilterableQuery ===

    public IFilterableQuery<TEntity> Where(Expression<Func<TEntity, bool>> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        return (IFilterableQuery<TEntity>)CreateWithState(State.WithFilter(predicate));
    }

    public IFilterableQuery<TEntity> WhereFullText(
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm)
    {
        ArgumentNullException.ThrowIfNull(propertySelector);
        ArgumentException.ThrowIfNullOrWhiteSpace(searchTerm);

        return WithFullText(new FullTextFilter(propertySelector, searchTerm, FullTextMode.Search, Configuration: null));
    }

    public IFilterableQuery<TEntity> WhereFreeText(
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm)
    {
        ArgumentNullException.ThrowIfNull(propertySelector);
        ArgumentException.ThrowIfNullOrWhiteSpace(searchTerm);

        return WithFullText(new FullTextFilter(propertySelector, searchTerm, FullTextMode.FreeText, Configuration: null));
    }

    /// <summary>
    /// Adds a full-text condition; the provider translates it when the query runs.
    /// </summary>
    public IFilterableQuery<TEntity> WithFullText(FullTextFilter filter)
        => (IFilterableQuery<TEntity>)CreateWithState(State.WithFullText(filter));

    public IIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, TProperty?>> navigationPropertyPath)
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        var include = new IncludeInfo
        {
            Expression = navigationPropertyPath,
            EntityType = typeof(TEntity),
            PropertyType = typeof(TProperty),
            IsCollection = false
        };

        var newState = State.WithInclude(include);
        return CreateIncludable<TProperty>(newState, include);
    }

    public IIncludableQuery<TEntity, TProperty> Include<TProperty>(
        Expression<Func<TEntity, IEnumerable<TProperty>?>> navigationPropertyPath)
    {
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        var include = new IncludeInfo
        {
            Expression = navigationPropertyPath,
            EntityType = typeof(TEntity),
            PropertyType = typeof(TProperty),
            IsCollection = true
        };

        var newState = State.WithInclude(include);
        return CreateIncludable<TProperty>(newState, include);
    }

    public IFilterableQuery<TEntity> Extension(Expression<Func<TEntity, object?>> extensionExpression)
    {
        ArgumentNullException.ThrowIfNull(extensionExpression);
        return (IFilterableQuery<TEntity>)CreateWithState(State.WithExtension(new ExtensionInfo
        {
            Property = extensionExpression,
            TargetType = typeof(TEntity),
        }));
    }

    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, TRelated?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => RelatedExtension<TRelated>(navigation, extensionExpression);

    public IFilterableQuery<TEntity> Extension<TRelated>(
        Expression<Func<TEntity, IEnumerable<TRelated>?>> navigation,
        Expression<Func<TRelated, object?>> extensionExpression)
        where TRelated : class
        => RelatedExtension<TRelated>(navigation, extensionExpression);

    private IFilterableQuery<TEntity> RelatedExtension<TRelated>(LambdaExpression navigation, Expression<Func<TRelated, object?>> extensionExpression)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(extensionExpression);
        return (IFilterableQuery<TEntity>)CreateWithState(State.WithExtension(new ExtensionInfo
        {
            Property = extensionExpression,
            TargetType = typeof(TRelated),
            Navigation = navigation,
        }));
    }

    public IFilterableQuery<TEntity> Select(Expression<Func<TEntity, TEntity>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return (IFilterableQuery<TEntity>)CreateWithState(State.WithSelect(selector));
    }

    public IFilterableQuery<TEntity> AsSingleQuery()
        => (IFilterableQuery<TEntity>)CreateWithState(State.WithSplitting(QuerySplitting.SingleQuery));

    public IFilterableQuery<TEntity> AsSplitQuery()
        => (IFilterableQuery<TEntity>)CreateWithState(State.WithSplitting(QuerySplitting.SplitQuery));

    public IFilterableQuery<TEntity> WithDeleted()
        => (IFilterableQuery<TEntity>)CreateWithState(State.WithSoftDeleteBehavior(SoftDeleteBehavior.IncludeAll));

    public IFilterableQuery<TEntity> OnlyDeleted()
    {
        if (!typeof(ISoftDeletable).IsAssignableFrom(typeof(TEntity)))
        {
            throw new InvalidOperationException(
                $"OnlyDeleted() requires {typeof(TEntity).Name} to implement {nameof(ISoftDeletable)}.");
        }

        return (IFilterableQuery<TEntity>)CreateWithState(State.WithSoftDeleteBehavior(SoftDeleteBehavior.OnlyDeleted));
    }

    // === IOrderableQuery ===

    public IOrderedQuery<TEntity> OrderBy<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        ArgumentNullException.ThrowIfNull(keySelector);

        var ordering = new OrderingInfo
        {
            Expression = keySelector,
            IsDescending = false,
            IsSecondary = false
        };

        return (IOrderedQuery<TEntity>)CreateWithState(State.WithOrdering(ordering));
    }

    public IOrderedQuery<TEntity> OrderByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        ArgumentNullException.ThrowIfNull(keySelector);

        var ordering = new OrderingInfo
        {
            Expression = keySelector,
            IsDescending = true,
            IsSecondary = false
        };

        return (IOrderedQuery<TEntity>)CreateWithState(State.WithOrdering(ordering));
    }

    // === IOrderedQuery ===

    public IOrderedQuery<TEntity> ThenBy<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        ArgumentNullException.ThrowIfNull(keySelector);

        var ordering = new OrderingInfo
        {
            Expression = keySelector,
            IsDescending = false,
            IsSecondary = true
        };

        return (IOrderedQuery<TEntity>)CreateWithState(State.WithOrdering(ordering));
    }

    public IOrderedQuery<TEntity> ThenByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector)
    {
        ArgumentNullException.ThrowIfNull(keySelector);

        var ordering = new OrderingInfo
        {
            Expression = keySelector,
            IsDescending = true,
            IsSecondary = true
        };

        return (IOrderedQuery<TEntity>)CreateWithState(State.WithOrdering(ordering));
    }

    // === IPageableQuery ===

    public ISkippedQuery<TEntity> Skip(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Skip count cannot be negative.");

        return (ISkippedQuery<TEntity>)CreateWithState(State.WithSkip(count));
    }

    IExecutableQuery<TEntity> IPageableQuery<TEntity>.Take(int count)
        => TakeCore(count);

    // === ISkippedQuery ===

    IExecutableQuery<TEntity> ISkippedQuery<TEntity>.Take(int count)
        => TakeCore(count);

    /// <summary>
    /// Take(0) is valid and means "no rows", as in LINQ and EF Core; only negative counts are rejected.
    /// </summary>
    private QueryBuilderBase<TEntity> TakeCore(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Take count cannot be negative.");

        return CreateWithState(State.WithTake(count));
    }

    // === IExecutableQuery (abstract - provider-specific) ===

    public abstract Task<TEntity?> GetAsync(CancellationToken cancellationToken = default);
    public abstract Task<TDto?> GetAsync<TDto>(CancellationToken cancellationToken = default);
    public abstract Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default);
    public abstract Task<TDto?> GetFirstAsync<TDto>(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<TDto>> ToListAsync<TDto>(CancellationToken cancellationToken = default);
    public abstract Task<IReadOnlyList<TResult>> ToListAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        CancellationToken cancellationToken = default);
    public abstract Task<bool> AnyAsync(CancellationToken cancellationToken = default);
    public abstract Task<int> CountAsync(CancellationToken cancellationToken = default);
    public abstract Task<int> UpdateRangeAsync(Action<TEntity> updateAction, CancellationToken cancellationToken = default);
    public abstract Task<int> DeleteRangeAsync(CancellationToken cancellationToken = default);

    // === IOrderedQuery pages (abstract - provider-specific) ===

    public abstract Task<Page<TEntity>> ToPageAsync(int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    public abstract Task<Page<TDto>> ToPageAsync<TDto>(int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    public abstract Task<Page<TResult>> ToPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
    public abstract Task<Page<TEntity>> ToLastPageAsync(int pageSize, CancellationToken cancellationToken = default);
    public abstract Task<Page<TDto>> ToLastPageAsync<TDto>(int pageSize, CancellationToken cancellationToken = default);
    public abstract Task<Page<TResult>> ToLastPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageSize,
        CancellationToken cancellationToken = default);

    // === ISoftDeleteRangeProvider ===

    /// <summary>
    /// Checks that <typeparamref name="TEntity"/> can be soft-deleted, then runs <see cref="SoftDeleteRangeCoreAsync"/>.
    /// </summary>
    /// <remarks>
    /// Explicit, so the method is not a member of the builder: applications reach it through
    /// <c>SoftDeleteRangeAsync</c>, which compiles only for an <see cref="ISoftDeletable"/> entity. The check stays for
    /// callers of the interface, before anything is read and also when the query cannot select a row.
    /// </remarks>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<int> ISoftDeleteRangeProvider<TEntity>.SoftDeleteRangeAsync(CancellationToken cancellationToken)
    {
        if (!typeof(ISoftDeletable).IsAssignableFrom(typeof(TEntity)))
        {
            throw new InvalidOperationException(
                $"SoftDeleteRangeAsync requires {typeof(TEntity).Name} to implement {nameof(ISoftDeletable)}: it has no "
                + "DeletedAt to set. Delete the rows with DeleteRangeAsync, or implement ISoftDeletable.");
        }

        return SoftDeleteRangeCoreAsync(cancellationToken);
    }

    /// <summary>
    /// Marks the rows the query selects deleted: the rows <see cref="ToListAsync(CancellationToken)"/> returns, skipping
    /// those already soft-deleted (they keep their DeletedAt). Sets DeletedAt and calls
    /// <see cref="ISoftDeletable.OnSoftDelete"/> on each of the others, saves only when there is one, and returns how
    /// many it marked.
    /// </summary>
    /// <remarks>Called only when <typeparamref name="TEntity"/> implements <see cref="ISoftDeletable"/>.</remarks>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of rows this call marked deleted.</returns>
    protected abstract Task<int> SoftDeleteRangeCoreAsync(CancellationToken cancellationToken);
}
