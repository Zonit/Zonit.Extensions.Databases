using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// The EF Core query builder every provider shares: translates the query state into an EF Core query, with the
/// provider-specific parts (full-text search) from a <see cref="DatabaseProvider"/>.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
/// <remarks>
/// <para>
/// This class uses Entity Framework Core and expression tree compilation which requires dynamic code generation.
/// Native AOT compilation may not work correctly with all features.
/// </para>
/// <para>
/// Query splitting (see <see cref="QuerySplitting"/>): <see cref="IFilterableQuery{TEntity}.AsSingleQuery"/> and
/// <see cref="IFilterableQuery{TEntity}.AsSplitQuery"/> win. Otherwise the context's <c>UseQuerySplittingBehavior</c>
/// applies when one is configured, and when none is, a query that loads a collection (a collection include at any
/// depth, or a collection in a projection) runs as a split query.
/// </para>
/// <para>
/// A split query reads with several statements; if the data changes between them so that EF Core cannot match the
/// rows, it throws <see cref="DbQueryConcurrencyException"/>. The read methods then run the query once more on a new
/// context (they do not track or write anything, so this has no side effect; it is what the EF Core documentation
/// recommends) and let a second failure propagate.
/// </para>
/// </remarks>
[RequiresUnreferencedCode("EF Core and expression trees require unreferenced code.")]
[RequiresDynamicCode("EF Core and expression trees require dynamic code generation.")]
internal sealed class DatabaseQueryBuilder<TEntity> : QueryBuilderBase<TEntity>
    where TEntity : class
{
    /// <summary>
    /// How many times a read runs when a split query fails with <see cref="DbQueryConcurrencyException"/>.
    /// </summary>
    private const int MaxReadAttempts = 2;

    private readonly IDbContextFactory<DbContext> _contextFactory;
    private readonly DatabaseProvider _provider;

    /// <summary>
    /// Creates a new query builder.
    /// </summary>
    public DatabaseQueryBuilder(
        QueryState<TEntity> state,
        IServiceProvider serviceProvider,
        IDbContextFactory<DbContext> contextFactory,
        DatabaseProvider provider,
        IMappingService mappingService)
        : base(state, serviceProvider, mappingService)
    {
        _contextFactory = contextFactory;
        _provider = provider;
    }

    /// <summary>
    /// <see langword="true"/> after <c>Take(0)</c>: the query cannot return or affect any row, so the executors return
    /// the empty result without creating a context or querying the database.
    /// </summary>
    private bool IsEmptyPage => State.Take == 0;

    /// <inheritdoc />
    protected override QueryBuilderBase<TEntity> CreateWithState(QueryState<TEntity> state)
    {
        return new DatabaseQueryBuilder<TEntity>(state, ServiceProvider, _contextFactory, _provider, MappingService);
    }

    /// <summary>
    /// Creates a context, runs <paramref name="execute"/> on the query built from the state and disposes the context.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <paramref name="execute"/> must materialize the result (ToListAsync, FirstOrDefaultAsync, CountAsync, ...):
    /// the context is disposed as soon as it completes. Work that does not need the context, such as applying
    /// extensions, runs afterwards.
    /// </para>
    /// <para>
    /// Only for reads: on <see cref="DbQueryConcurrencyException"/> the whole query runs again on a new context.
    /// </para>
    /// </remarks>
    /// <param name="execute">Materializes the result.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="projection">A projection <paramref name="execute"/> applies on top of the built query, so the
    /// splitting decision can take the collections it loads into account.</param>
    private Task<TResult> ExecuteAsync<TResult>(
        Func<IQueryable<TEntity>, CancellationToken, Task<TResult>> execute,
        CancellationToken cancellationToken,
        LambdaExpression? projection = null)
        => ExecuteOnContextAsync(
            (context, ct) => execute(BuildQuery(context, projection), ct),
            cancellationToken);

    /// <summary>
    /// Creates a context, runs <paramref name="execute"/> on it and disposes it; runs once more on a new context when a
    /// split query fails with <see cref="DbQueryConcurrencyException"/>. Only for reads.
    /// </summary>
    private async Task<TResult> ExecuteOnContextAsync<TResult>(
        Func<DbContext, CancellationToken, Task<TResult>> execute,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                return await execute(context, cancellationToken).ConfigureAwait(false);
            }
            catch (DbQueryConcurrencyException) when (attempt < MaxReadAttempts)
            {
                // The rows changed between the statements of a split query. Nothing was tracked or written, so the
                // query is simply run again on a new context.
            }
        }
    }

    /// <summary>
    /// Builds the query on the given context. The caller owns the context.
    /// </summary>
    /// <param name="context">The context to query.</param>
    /// <param name="projection">See <see cref="ExecuteAsync{TResult}"/>.</param>
    private IQueryable<TEntity> BuildQuery(DbContext context, LambdaExpression? projection = null)
    {
        IQueryable<TEntity> query = ApplySplitting(ApplySoftDelete(context.Set<TEntity>()), context, projection)
            .AsNoTracking();

        query = ApplyFilters(query, context);

        // Apply includes
        query = ApplyIncludes(query);

        // Apply orderings
        query = ApplyOrderings(query);

        // Apply select projection
        if (State.Select is not null)
        {
            query = query.Select(State.Select);
        }

        // Apply pagination
        return ApplyPaging(query);
    }

    /// <summary>
    /// Builds the query that <c>UpdateRangeAsync</c> and <c>DeleteRangeAsync</c> affect: the filter, the ordering and
    /// the paging of the state, so the rows are the ones a read of the same query returns. Includes and the projection
    /// do not change which rows are selected, so they are left out.
    /// </summary>
    private IQueryable<TEntity> BuildBulkQuery(IQueryable<TEntity> query, DbContext context)
        => ApplyPaging(ApplyOrderings(ApplyFilters(query, context)));

    /// <summary>
    /// Applies the <c>Where</c> filter and the full-text conditions, which the provider translates on
    /// <paramref name="context"/>.
    /// </summary>
    private IQueryable<TEntity> ApplyFilters(IQueryable<TEntity> query, DbContext context)
    {
        if (State.Filter is not null)
        {
            query = query.Where(State.Filter);
        }

        foreach (var fullText in State.FullTextFilters)
        {
            query = query.Where(_provider.BuildFullTextPredicate<TEntity>(context, fullText));
        }

        return query;
    }

    /// <summary>
    /// Applies <c>Skip</c> and <c>Take</c> of the state.
    /// </summary>
    private IQueryable<TEntity> ApplyPaging(IQueryable<TEntity> query)
    {
        if (State.Skip.HasValue)
        {
            query = query.Skip(State.Skip.Value);
        }

        if (State.Take.HasValue)
        {
            query = query.Take(State.Take.Value);
        }

        return query;
    }

    /// <summary>
    /// Applies <see cref="QueryState{TEntity}.SoftDeleteBehavior"/>: bypasses the <see cref="SoftDeleteQueryFilter.Name"/>
    /// filter for <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, and keeps only deleted rows for the latter.
    /// </summary>
    private IQueryable<TEntity> ApplySoftDelete(IQueryable<TEntity> query)
    {
        return State.SoftDeleteBehavior switch
        {
            SoftDeleteBehavior.IncludeAll => query.IgnoreQueryFilters([SoftDeleteQueryFilter.Name]),
            SoftDeleteBehavior.OnlyDeleted => query
                .IgnoreQueryFilters([SoftDeleteQueryFilter.Name])
                .Where(SoftDeleteExpressions.Deleted<TEntity>()),
            _ => query
        };
    }

    /// <summary>
    /// Applies the query splitting policy described on the class.
    /// </summary>
    private IQueryable<TEntity> ApplySplitting(IQueryable<TEntity> query, DbContext context, LambdaExpression? projection)
    {
        switch (State.Splitting)
        {
            case QuerySplitting.SingleQuery:
                return query.AsSingleQuery();
            case QuerySplitting.SplitQuery:
                return query.AsSplitQuery();
        }

        // Most queries load no collection: decide that from the expression before looking at the context options. The
        // context's own UseQuerySplittingBehavior applies (a per-query AsSplitQuery would override it).
        return LoadsCollection(projection) && !HasConfiguredSplittingBehavior(context) ? query.AsSplitQuery() : query;
    }

    /// <summary>
    /// Whether the context options set <c>UseQuerySplittingBehavior</c>.
    /// </summary>
    private static bool HasConfiguredSplittingBehavior(DbContext context)
    {
        foreach (var extension in context.GetService<IDbContextOptions>().Extensions)
        {
            if (extension is RelationalOptionsExtension relational)
                return relational.QuerySplittingBehavior is not null;
        }

        return false;
    }

    /// <summary>
    /// Whether the query loads a related collection: an include tree containing a collection navigation, or a
    /// projection that reads one.
    /// </summary>
    /// <remarks>
    /// Errs on the side of <see langword="true"/> (for example <c>x.Posts.Count()</c> in a projection): EF Core runs a
    /// query that materializes no collection as one statement even when it is marked as split.
    /// </remarks>
    private bool LoadsCollection(LambdaExpression? projection)
    {
        foreach (var include in State.Includes)
        {
            if (IncludesCollection(include))
                return true;
        }

        return CollectionAccessFinder.Contains(State.Select) || CollectionAccessFinder.Contains(projection);
    }

    private static bool IncludesCollection(IncludeInfo include)
    {
        if (include.IsCollection || CollectionTypes.IsCollection(include.Expression.ReturnType))
            return true;

        foreach (var thenInclude in include.ThenIncludes)
        {
            if (IncludesCollection(thenInclude))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Finds a member access or method call of a collection type in an expression.
    /// </summary>
    private sealed class CollectionAccessFinder : ExpressionVisitor
    {
        private bool _found;

        public static bool Contains(LambdaExpression? expression)
        {
            if (expression is null)
                return false;

            var finder = new CollectionAccessFinder();
            finder.Visit(expression.Body);
            return finder._found;
        }

        public override Expression? Visit(Expression? node)
        {
            if (_found || node is null)
                return node;

            if (node is MemberExpression or MethodCallExpression && CollectionTypes.IsCollection(node.Type))
            {
                _found = true;
                return node;
            }

            return base.Visit(node);
        }
    }

    /// <summary>
    /// Applies include operations to the query.
    /// </summary>
    private IQueryable<TEntity> ApplyIncludes(IQueryable<TEntity> query)
    {
        var path = new List<IncludeInfo>();

        foreach (var include in State.Includes)
        {
            query = ApplyIncludeRecursive(query, include, path);
        }
        return query;
    }

    /// <summary>
    /// Walks an include tree and applies one <c>Include(...).ThenInclude(...)...</c> chain per root-to-leaf path,
    /// using AOT-safe expression trees.
    /// </summary>
    /// <remarks>
    /// A <c>ThenInclude</c> can only continue the chain it was called on, so sibling branches (two ThenIncludes under
    /// the same node) cannot share one chain. Each leaf gets its own chain from the root, as EF Core users write it;
    /// EF Core merges the repeated Include of the shared prefix.
    /// </remarks>
    /// <param name="query">The query to add the includes to.</param>
    /// <param name="include">The node to visit.</param>
    /// <param name="path">The nodes from the root down to the parent of <paramref name="include"/>.</param>
    private static IQueryable<TEntity> ApplyIncludeRecursive(
        IQueryable<TEntity> query,
        IncludeInfo include,
        List<IncludeInfo> path)
    {
        path.Add(include);

        if (include.ThenIncludes.Count == 0)
        {
            query = ApplyIncludePath(query, path);
        }
        else
        {
            foreach (var thenInclude in include.ThenIncludes)
            {
                query = ApplyIncludeRecursive(query, thenInclude, path);
            }
        }

        path.RemoveAt(path.Count - 1);
        return query;
    }

    /// <summary>
    /// Applies <c>Include(path[0]).ThenInclude(path[1])...ThenInclude(path[^1])</c>.
    /// </summary>
    private static IQueryable<TEntity> ApplyIncludePath(IQueryable<TEntity> query, List<IncludeInfo> path)
    {
        var includableQuery = ApplyIncludeAot(query, path[0]);

        for (var i = 1; i < path.Count; i++)
        {
            includableQuery = ApplyThenIncludeAot(includableQuery, path[i]);
        }

        return includableQuery;
    }

    /// <summary>
    /// AOT-safe Include using Expression.Call.
    /// </summary>
    /// <remarks>
    /// The <c>TProperty</c> type argument is the type the lambda returns, not the navigation's element type: for a
    /// collection include that is the collection type (for example <c>IEnumerable&lt;Post&gt;</c> for a filtered
    /// include), which is what EF Core's <c>Include&lt;TEntity, TProperty&gt;</c> expects.
    /// </remarks>
    private static IQueryable<TEntity> ApplyIncludeAot(IQueryable<TEntity> query, IncludeInfo include)
    {
        var includeCall = Expression.Call(
            typeof(EntityFrameworkQueryableExtensions),
            nameof(EntityFrameworkQueryableExtensions.Include),
            [typeof(TEntity), include.Expression.ReturnType],
            query.Expression,
            Expression.Quote(include.Expression));

        return query.Provider.CreateQuery<TEntity>(includeCall);
    }

    /// <summary>
    /// AOT-safe ThenInclude using Expression.Call.
    /// </summary>
    /// <remarks>
    /// The type arguments come from the lambda: <c>TPreviousProperty</c> is its parameter type and <c>TProperty</c>
    /// its return type. EF Core has two <c>ThenInclude</c> overloads with these type arguments: one continues from a
    /// reference (<c>IIncludableQueryable&lt;TEntity, TPreviousProperty&gt;</c>), the other from the elements of a
    /// collection (<c>IIncludableQueryable&lt;TEntity, IEnumerable&lt;TPreviousProperty&gt;&gt;</c>).
    /// <see cref="Expression.Call(Type, string, Type[], Expression[])"/> picks the one the source is assignable to.
    /// The source is the previous Include/ThenInclude call, typed <c>IIncludableQueryable&lt;TEntity, X&gt;</c> where
    /// <c>X</c> is the previous lambda's return type; EF's interface is covariant, so a <c>List&lt;Post&gt;</c> or
    /// <c>IEnumerable&lt;Post&gt;</c> navigation followed by a lambda taking a <c>Post</c> resolves to the collection overload.
    /// </remarks>
    private static IQueryable<TEntity> ApplyThenIncludeAot(IQueryable<TEntity> query, IncludeInfo thenInclude)
    {
        var navigationPropertyPath = thenInclude.Expression;

        var thenIncludeCall = Expression.Call(
            typeof(EntityFrameworkQueryableExtensions),
            nameof(EntityFrameworkQueryableExtensions.ThenInclude),
            [typeof(TEntity), navigationPropertyPath.Parameters[0].Type, navigationPropertyPath.ReturnType],
            query.Expression,
            Expression.Quote(navigationPropertyPath));

        return query.Provider.CreateQuery<TEntity>(thenIncludeCall);
    }

    /// <summary>
    /// Applies ordering operations to the query using AOT-safe expression trees.
    /// </summary>
    private IQueryable<TEntity> ApplyOrderings(IQueryable<TEntity> query)
    {
        IOrderedQueryable<TEntity>? orderedQuery = null;

        foreach (var ordering in State.Orderings)
        {
            var keySelector = ordering.Expression;

            if (orderedQuery is null || !ordering.IsSecondary)
            {
                // First OrderBy
                orderedQuery = ordering.IsDescending
                    ? ApplyOrderByDescendingAot(query, keySelector)
                    : ApplyOrderByAot(query, keySelector);
            }
            else
            {
                // ThenBy
                orderedQuery = ordering.IsDescending
                    ? ApplyThenByDescendingAot(orderedQuery, keySelector)
                    : ApplyThenByAot(orderedQuery, keySelector);
            }
        }

        return orderedQuery ?? query;
    }

    /// <summary>
    /// AOT-safe OrderBy using Expression.Call instead of MakeGenericMethod.
    /// </summary>
    private static IOrderedQueryable<TEntity> ApplyOrderByAot(IQueryable<TEntity> query, LambdaExpression keySelector)
    {
        var orderByCall = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.OrderBy),
            [typeof(TEntity), keySelector.ReturnType],
            query.Expression,
            Expression.Quote(keySelector));

        return (IOrderedQueryable<TEntity>)query.Provider.CreateQuery<TEntity>(orderByCall);
    }

    /// <summary>
    /// AOT-safe OrderByDescending using Expression.Call instead of MakeGenericMethod.
    /// </summary>
    private static IOrderedQueryable<TEntity> ApplyOrderByDescendingAot(IQueryable<TEntity> query, LambdaExpression keySelector)
    {
        var orderByCall = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.OrderByDescending),
            [typeof(TEntity), keySelector.ReturnType],
            query.Expression,
            Expression.Quote(keySelector));

        return (IOrderedQueryable<TEntity>)query.Provider.CreateQuery<TEntity>(orderByCall);
    }

    /// <summary>
    /// AOT-safe ThenBy using Expression.Call instead of MakeGenericMethod.
    /// </summary>
    private static IOrderedQueryable<TEntity> ApplyThenByAot(IOrderedQueryable<TEntity> query, LambdaExpression keySelector)
    {
        var thenByCall = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.ThenBy),
            [typeof(TEntity), keySelector.ReturnType],
            query.Expression,
            Expression.Quote(keySelector));

        return (IOrderedQueryable<TEntity>)query.Provider.CreateQuery<TEntity>(thenByCall);
    }

    /// <summary>
    /// AOT-safe ThenByDescending using Expression.Call instead of MakeGenericMethod.
    /// </summary>
    private static IOrderedQueryable<TEntity> ApplyThenByDescendingAot(IOrderedQueryable<TEntity> query, LambdaExpression keySelector)
    {
        var thenByCall = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.ThenByDescending),
            [typeof(TEntity), keySelector.ReturnType],
            query.Expression,
            Expression.Quote(keySelector));

        return (IOrderedQueryable<TEntity>)query.Provider.CreateQuery<TEntity>(thenByCall);
    }

    /// <summary>
    /// Loads the <c>.Extension(...)</c> properties of the rows a read returned, and of the related entities their
    /// included navigations hold: one DI scope for the read, and for each extension one
    /// <see cref="IDatabaseExtension.InitializeManyAsync"/> call with the distinct ids of the objects whose property is
    /// still null. The provider is resolved and the navigation checked even when there are no rows, so a mistake fails
    /// every time.
    /// </summary>
    /// <param name="entities">The rows the read returned.</param>
    /// <param name="model">The model of the context that read them, to tell which navigations were loaded.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">
    /// The expression does not select a settable property with a <c>Guid</c> <c>{Property}Id</c> next to it, no
    /// <see cref="IDatabaseExtension{TExtension}"/> is registered for the property type, or a navigation on the path
    /// is not included.
    /// </exception>
    private async Task ApplyExtensionsAsync(IReadOnlyList<TEntity> entities, IModel model, CancellationToken cancellationToken)
    {
        var scope = ServiceProvider.CreateAsyncScope();
        await using var _ = scope.ConfigureAwait(false);

        foreach (var extension in State.Extensions)
        {
            var target = ExtensionTarget.For(extension.Property, extension.TargetType);

            IReadOnlyList<object> objects = entities;
            if (extension.Navigation is not null)
            {
                var path = extension.ParsedNavigation ??= NavigationPath.Parse(extension.Navigation, extension.TargetType);
                path.EnsureLoaded(State.Includes, model, extension);
                objects = path.Follow(entities);
            }

            var provider = target.ResolveProvider(scope.ServiceProvider);

            List<(object Target, Guid Id)>? pending = null;
            foreach (var item in objects)
            {
                if (target.Property.GetValue(item) is null
                    && target.ForeignKey.GetValue(item) is Guid id
                    && id != Guid.Empty)
                {
                    (pending ??= []).Add((item, id));
                }
            }

            if (pending is null)
                continue;

            var ids = pending.Select(row => row.Id).Distinct().ToList();
            var loaded = await provider.InitializeManyAsync(ids, cancellationToken).ConfigureAwait(false);

            // Objects with the same id share the loaded instance.
            foreach (var (item, id) in pending)
            {
                if (loaded.TryGetValue(id, out var value))
                    target.Property.SetValue(item, value);
            }
        }
    }

    // === IExecutableQuery Implementation ===

    public override Task<TEntity?> GetAsync(CancellationToken cancellationToken = default)
        => GetFirstAsync(cancellationToken);

    public override async Task<TDto?> GetAsync<TDto>(CancellationToken cancellationToken = default)
        where TDto : default
    {
        var entity = await GetAsync(cancellationToken).ConfigureAwait(false);
        return MappingService.Map<TDto>(entity);
    }

    public override async Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default)
    {
        if (IsEmptyPage)
            return null;

        IModel? model = null;
        var result = await ExecuteOnContextAsync(
            (context, ct) =>
            {
                model = context.Model;
                return BuildQuery(context).FirstOrDefaultAsync(ct);
            },
            cancellationToken).ConfigureAwait(false);

        // Extensions load external data and do not need the (already disposed) context.
        if (State.Extensions.Count > 0)
        {
            await ApplyExtensionsAsync(result is null ? [] : [result], model!, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public override async Task<TDto?> GetFirstAsync<TDto>(CancellationToken cancellationToken = default)
        where TDto : default
    {
        var entity = await GetFirstAsync(cancellationToken).ConfigureAwait(false);
        return MappingService.Map<TDto>(entity);
    }

    public override async Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default)
    {
        // Same result as a query that matches no rows.
        if (IsEmptyPage)
            return [];

        IModel? model = null;
        var result = await ExecuteOnContextAsync(
            (context, ct) =>
            {
                model = context.Model;
                return BuildQuery(context).ToListAsync(ct);
            },
            cancellationToken).ConfigureAwait(false);

        // Extensions load external data and do not need the (already disposed) context.
        if (State.Extensions.Count > 0)
        {
            await ApplyExtensionsAsync(result, model!, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public override async Task<IReadOnlyList<TDto>> ToListAsync<TDto>(CancellationToken cancellationToken = default)
        where TDto : default
    {
        var entities = await ToListAsync(cancellationToken).ConfigureAwait(false);

        // ?? []: a mapping service compiled against the 1.1.x contract may still return null for an empty input.
        return MappingService.MapList<TDto>(entities) ?? [];
    }

    public override async Task<IReadOnlyList<TResult>> ToListAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        CancellationToken cancellationToken = default)
    {
        if (IsEmptyPage)
            return [];

        return await ExecuteAsync(
            (query, ct) => query.Select(selector).ToListAsync(ct),
            cancellationToken,
            selector).ConfigureAwait(false);
    }

    public override async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        if (IsEmptyPage)
            return false;

        return await ExecuteAsync(
            static (query, ct) => query.AnyAsync(ct),
            cancellationToken).ConfigureAwait(false);
    }

    public override async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        if (IsEmptyPage)
            return 0;

        return await ExecuteAsync(
            static (query, ct) => query.CountAsync(ct),
            cancellationToken).ConfigureAwait(false);
    }

    // === Pages ===

    public override async Task<Page<TEntity>> ToPageAsync(int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        return await ReadEntityPageAsync(pageNumber, pageSize, cancellationToken).ConfigureAwait(false);
    }

    public override async Task<Page<TDto>> ToPageAsync<TDto>(int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        return MapPage<TDto>(await ReadEntityPageAsync(pageNumber, pageSize, cancellationToken).ConfigureAwait(false));
    }

    public override Task<Page<TResult>> ToPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        return ReadPageAsync(pageNumber, pageSize, (query, ct) => query.Select(selector).ToListAsync(ct), selector, cancellationToken);
    }

    public override Task<Page<TEntity>> ToLastPageAsync(int pageSize, CancellationToken cancellationToken = default)
        => ReadEntityPageAsync(pageNumber: null, pageSize, cancellationToken);

    public override async Task<Page<TDto>> ToLastPageAsync<TDto>(int pageSize, CancellationToken cancellationToken = default)
        => MapPage<TDto>(await ReadEntityPageAsync(pageNumber: null, pageSize, cancellationToken).ConfigureAwait(false));

    public override Task<Page<TResult>> ToLastPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selector);
        return ReadPageAsync(null, pageSize, (query, ct) => query.Select(selector).ToListAsync(ct), selector, cancellationToken);
    }

    private async Task<Page<TEntity>> ReadEntityPageAsync(int? pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        IModel? model = null;
        var page = await ReadPageAsync(
            pageNumber,
            pageSize,
            static (query, ct) => query.ToListAsync(ct),
            null,
            cancellationToken,
            context => model = context.Model).ConfigureAwait(false);

        // Extensions load external data and do not need the (already disposed) context.
        if (State.Extensions.Count > 0)
        {
            await ApplyExtensionsAsync(page.Items, model!, cancellationToken).ConfigureAwait(false);
        }

        return page;
    }

    // A custom IMappingService may still return null for an empty input, as its 1.1.x contract allowed.
    private Page<TDto> MapPage<TDto>(Page<TEntity> page)
        => new(MappingService.MapList<TDto>(page.Items) ?? [], page.Number, page.Size, page.TotalCount);

    /// <summary>
    /// Reads page <paramref name="pageNumber"/>, or the last page when it is <see langword="null"/>: a <c>COUNT</c> of
    /// the rows the query selects, then the page's rows on the same context, ordered by the query's orderings and
    /// then the primary key. A page nearer the end than the start is read with every ordering reversed, skipping the
    /// rows after it, and reversed back in memory: the database skips fewer rows. A page that skips rows is read keys
    /// first (<see cref="BuildPageQuery"/>).
    /// </summary>
    private Task<Page<TResult>> ReadPageAsync<TResult>(
        int? pageNumber,
        int pageSize,
        Func<IQueryable<TEntity>, CancellationToken, Task<List<TResult>>> fetch,
        LambdaExpression? projection,
        CancellationToken cancellationToken,
        Action<DbContext>? onContext = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        if (State.Skip.HasValue || State.Take.HasValue)
        {
            // Not reachable through the interfaces: Skip and Take do not return an IOrderedQuery.
            throw new InvalidOperationException("A query with Skip or Take cannot be read as pages.");
        }

        return ExecuteOnContextAsync(async (context, ct) =>
        {
            onContext?.Invoke(context);
            var totalCount = await ApplyFilters(ApplySoftDelete(context.Set<TEntity>()), context)
                .CountAsync(ct)
                .ConfigureAwait(false);

            var pageCount = (int)((totalCount + (long)pageSize - 1) / pageSize);
            var number = pageNumber ?? Math.Max(pageCount, 1);

            if (number > pageCount)
                return new Page<TResult>([], number, pageSize, totalCount);

            // number <= pageCount, so the page starts inside the rows.
            var offset = (int)((long)(number - 1) * pageSize);
            var count = Math.Min(pageSize, totalCount - offset);
            var offsetFromEnd = totalCount - offset - count;
            var reverse = offsetFromEnd < offset;

            var orderings = WithKeyTieBreaker(State.Orderings, context);
            var skip = reverse ? offsetFromEnd : offset;

            var items = await fetch(
                BuildPageQuery(context, reverse ? Reversed(orderings) : orderings, skip, count, projection),
                ct).ConfigureAwait(false);
            if (reverse)
                items.Reverse();

            return new Page<TResult>(items, number, pageSize, totalCount);
        }, cancellationToken);
    }

    /// <summary>
    /// The query of one page: <paramref name="count"/> rows after skipping <paramref name="skip"/> in the order of
    /// <paramref name="orderings"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When rows are skipped and the entity has a single-column primary key, the page is read keys first:
    /// <c>WHERE Id IN (SELECT Id … ORDER BY … OFFSET @skip FETCH NEXT @count)</c>, then the orderings again outside.
    /// The subquery holds the filter, the soft-delete condition, the ordering and the paging, and reads only those
    /// columns and the key, so an index on them can answer it without looking up the rows it skips; the outer query
    /// loads the page's rows with the includes and the projection. Skip and Take are read from a
    /// <see cref="PageWindow"/>, which EF Core sends as parameters (it inlines the constants of a subquery's Skip and
    /// Take, which would compile a query and a plan per page number), so one plan serves every page.
    /// </para>
    /// <para>
    /// A page that skips nothing (the first, or the last read from the end) gains nothing from it, and an entity
    /// without a key, or with a composite one, has no single column to select: those are read with OFFSET on the
    /// query itself.
    /// </para>
    /// </remarks>
    private IQueryable<TEntity> BuildPageQuery(
        DbContext context,
        List<OrderingInfo> orderings,
        int skip,
        int count,
        LambdaExpression? projection)
    {
        var page = State with { Orderings = orderings, Skip = skip == 0 ? null : skip, Take = count };
        var key = context.Model.FindEntityType(typeof(TEntity))?.FindPrimaryKey();

        if (skip == 0 || key is not { Properties: [var keyProperty] })
            return ((DatabaseQueryBuilder<TEntity>)CreateWithState(page)).BuildQuery(context, projection);

        // The keys of the page: the rows the read selects (filter, soft delete, ordering), then the page of them, key
        // column only.
        var rows = ((DatabaseQueryBuilder<TEntity>)CreateWithState(page with { Skip = null, Take = null }))
            .BuildBulkQuery(ApplySoftDelete(context.Set<TEntity>()), context)
            .Expression;

        var window = Expression.Constant(new PageWindow(skip, count));
        rows = Expression.Call(typeof(Queryable), nameof(Queryable.Skip), [typeof(TEntity)], rows,
            Expression.Property(window, nameof(PageWindow.Skip)));
        rows = Expression.Call(typeof(Queryable), nameof(Queryable.Take), [typeof(TEntity)], rows,
            Expression.Property(window, nameof(PageWindow.Take)));

        var inner = Expression.Parameter(typeof(TEntity), "e");
        var keys = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Select),
            [typeof(TEntity), keyProperty.ClrType],
            rows,
            Expression.Quote(Expression.Lambda(KeyAccess(inner, keyProperty), inner)));

        var outer = Expression.Parameter(typeof(TEntity), "e");
        var inPage = Expression.Lambda<Func<TEntity, bool>>(
            Expression.Call(typeof(Queryable), nameof(Queryable.Contains), [keyProperty.ClrType], keys, KeyAccess(outer, keyProperty)),
            outer);

        // The rows of those keys, in the page's order, with the includes and the projection. The filter is already in
        // the subquery; the soft-delete behavior stays the same, so both parts see the same rows.
        return ((DatabaseQueryBuilder<TEntity>)CreateWithState(State with
        {
            Filter = inPage,
            FullTextFilters = [],
            Orderings = orderings,
            Skip = null,
            Take = null,
        })).BuildQuery(context, projection);
    }

    /// <summary>
    /// The orderings followed by the primary key properties the orderings do not already sort by, so rows with equal
    /// ordering keys always come in one order and a row cannot appear on two pages. A keyless entity gets none.
    /// </summary>
    private static List<OrderingInfo> WithKeyTieBreaker(IReadOnlyList<OrderingInfo> orderings, DbContext context)
    {
        var result = new List<OrderingInfo>(orderings);
        var key = context.Model.FindEntityType(typeof(TEntity))?.FindPrimaryKey();
        if (key is null)
            return result;

        foreach (var (name, selector) in KeySelectors.GetValue(key, static key => [.. key.Properties.Select(KeySelector)]))
        {
            if (orderings.Any(ordering => SortsBy(ordering.Expression, name)))
                continue;

            result.Add(new OrderingInfo { Expression = selector, IsSecondary = true });
        }

        return result;
    }

    /// <summary>
    /// The primary key's property selectors, built once per key of the model (a model lives as long as its context
    /// type, so the table does not keep a discarded one alive).
    /// </summary>
    private static readonly ConditionalWeakTable<IKey, (string Name, LambdaExpression Selector)[]> KeySelectors = new();

    private static (string Name, LambdaExpression Selector) KeySelector(IProperty property)
    {
        var parameter = Expression.Parameter(typeof(TEntity), "e");
        return (property.Name, Expression.Lambda(KeyAccess(parameter, property), parameter));
    }

    /// <summary>
    /// The skip and take of a keys-first page. EF Core turns a property of a constant into a parameter named after the
    /// property, like a captured variable; two <c>EF.Parameter(6)</c> calls would instead share one parameter when
    /// the values are equal, which is another query shape to compile.
    /// </summary>
    private sealed record PageWindow(int Skip, int Take);

    /// <summary>
    /// <c>e.Key</c>, or <c>EF.Property&lt;T&gt;(e, "Key")</c> for a shadow or field-only key property.
    /// </summary>
    private static Expression KeyAccess(ParameterExpression entity, IProperty property)
        => property.PropertyInfo is { } propertyInfo
            ? Expression.Property(entity, propertyInfo)
            : Expression.Call(typeof(EF), nameof(EF.Property), [property.ClrType], entity, Expression.Constant(property.Name));

    private static bool SortsBy(LambdaExpression ordering, string propertyName)
    {
        var body = ordering.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : ordering.Body;
        return body is MemberExpression member && member.Expression == ordering.Parameters[0] && member.Member.Name == propertyName;
    }

    private static List<OrderingInfo> Reversed(List<OrderingInfo> orderings)
        => orderings
            .Select(ordering => new OrderingInfo
            {
                Expression = ordering.Expression,
                IsDescending = !ordering.IsDescending,
                IsSecondary = ordering.IsSecondary,
            })
            .ToList();

    public override async Task<int> UpdateRangeAsync(Action<TEntity> updateAction, CancellationToken cancellationToken = default)
    {
        // Take(0) selects no rows, so nothing is updated (same result as when no row matches).
        if (IsEmptyPage)
            return 0;

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Same rows as a read: soft-deleted ones only with WithDeleted()/OnlyDeleted(), and ordering and paging apply,
        // so only the selected page is updated. Tracked whatever the context's default tracking behavior is: the change
        // tracker then writes only the columns the action changed, and only the rows it changed, so a concurrent change
        // to another column is kept and the count is the number of rows actually updated.
        var query = BuildBulkQuery(ApplySoftDelete(context.Set<TEntity>()), context).AsTracking();

        var entities = await query.ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var entity in entities)
        {
            updateAction(entity);
        }

        return await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task<int> DeleteRangeAsync(CancellationToken cancellationToken = default)
    {
        // Take(0) selects no rows, so nothing is deleted.
        if (IsEmptyPage)
            return 0;

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // A hard delete of every matching row, soft-deleted ones included (as before the soft-delete filter existed),
        // also of an ISoftDeletable entity; OnlyDeleted() narrows it to the soft-deleted rows, which purges them.
        IQueryable<TEntity> query = context.Set<TEntity>().IgnoreQueryFilters([SoftDeleteQueryFilter.Name]);

        if (State.SoftDeleteBehavior == SoftDeleteBehavior.OnlyDeleted)
        {
            query = query.Where(SoftDeleteExpressions.Deleted<TEntity>());
        }

        // Ordering and paging apply, as in reads: only the selected page is deleted. EF Core translates a paged
        // ExecuteDelete by selecting the page's keys in a subquery.
        query = BuildBulkQuery(query, context);

        return await query.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Marks the selected rows deleted: the rows a read of the query returns, loaded tracked so only DeletedAt and what
    /// <see cref="ISoftDeletable.OnSoftDelete"/> changes is written. OnSoftDelete is code in the entity, so it cannot
    /// run in a single <c>UPDATE</c> statement the way a hard delete runs as one <c>DELETE</c>.
    /// </summary>
    /// <remarks>The base class checked that <typeparamref name="TEntity"/> implements <see cref="ISoftDeletable"/>.</remarks>
    protected override async Task<int> SoftDeleteRangeCoreAsync(CancellationToken cancellationToken)
    {
        // Take(0) selects no rows, so nothing is marked.
        if (IsEmptyPage)
            return 0;

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        // Same rows as a read, as UpdateRangeAsync selects them: soft-deleted ones only with WithDeleted()/OnlyDeleted(),
        // ordering and paging apply, so a page is a page of the rows that are not deleted yet.
        var query = BuildBulkQuery(ApplySoftDelete(context.Set<TEntity>()), context).AsTracking();
        var entities = await query.ToListAsync(cancellationToken).ConfigureAwait(false);

        var deletedAt = DateTimeOffset.UtcNow;
        var count = 0;

        foreach (var entity in entities)
        {
            // A row that is already deleted keeps its DeletedAt, as SoftDeleteAsync(id) of it does.
            var softDeletable = (ISoftDeletable)entity;
            if (softDeletable.DeletedAt.HasValue)
                continue;

            softDeletable.DeletedAt = deletedAt;
            softDeletable.OnSoftDelete();
            count++;
        }

        if (count > 0)
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return count;
    }
}
