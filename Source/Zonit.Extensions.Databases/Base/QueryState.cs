using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Stores the state of include operations for query building.
/// Supports nested ThenInclude chains.
/// </summary>
internal sealed class IncludeInfo
{
    /// <summary>
    /// The expression representing the navigation property to include.
    /// </summary>
    public required LambdaExpression Expression { get; init; }

    /// <summary>
    /// The type of entity this include starts from.
    /// </summary>
    public required Type EntityType { get; init; }

    /// <summary>
    /// The type of the navigation property being included.
    /// When <see cref="IsCollection"/> is <see langword="true"/> this is the element type of the collection.
    /// </summary>
    /// <remarks>
    /// Providers should take the type arguments for EF Core's <c>Include</c>/<c>ThenInclude</c> from
    /// <see cref="Expression"/> (its parameter and return types), not from this property: a filtered collection include
    /// returns <c>IEnumerable&lt;T&gt;</c>, while this property holds <c>T</c>.
    /// </remarks>
    public required Type PropertyType { get; init; }

    /// <summary>
    /// Whether the include was added through an overload taking a collection (<c>IEnumerable&lt;T&gt;</c>).
    /// A collection navigation included through the non-collection overload (for example a <c>List&lt;T&gt;</c>
    /// navigation) has this set to <see langword="false"/>.
    /// </summary>
    public bool IsCollection { get; init; }

    /// <summary>
    /// Nested ThenInclude operations.
    /// </summary>
    /// <remarks>
    /// An <see cref="IncludeInfo"/> held by a <see cref="QueryState{TEntity}"/> can be shared by several queries built
    /// from the same base, so the query builder never adds to this list after the node is in a state: ThenInclude
    /// copies the path to the node instead.
    /// </remarks>
    public List<IncludeInfo> ThenIncludes { get; } = [];

    /// <summary>
    /// Creates a copy of this node with the same expression and types and an empty <see cref="ThenIncludes"/> list.
    /// </summary>
    internal IncludeInfo CopyWithoutThenIncludes() => new()
    {
        Expression = Expression,
        EntityType = EntityType,
        PropertyType = PropertyType,
        IsCollection = IsCollection
    };
}

/// <summary>
/// An <c>.Extension(...)</c> of a query: the extension property of <see cref="TargetType"/>, and the navigation from
/// the queried entity to those objects (none for the entity itself).
/// </summary>
internal sealed class ExtensionInfo
{
    /// <summary>
    /// The extension property, a lambda over <see cref="TargetType"/>.
    /// </summary>
    public required LambdaExpression Property { get; init; }

    /// <summary>
    /// The type that declares the extension property: the queried entity, or the related entity.
    /// </summary>
    public required Type TargetType { get; init; }

    /// <summary>
    /// The path from the queried entity to the related entities, or <see langword="null"/> for the entity itself.
    /// </summary>
    public LambdaExpression? Navigation { get; init; }
}

/// <summary>
/// Stores ordering information for query building.
/// </summary>
internal sealed class OrderingInfo
{
    /// <summary>
    /// The expression to order by.
    /// </summary>
    public required LambdaExpression Expression { get; init; }

    /// <summary>
    /// Whether to order descending.
    /// </summary>
    public bool IsDescending { get; init; }

    /// <summary>
    /// Whether this is a secondary ordering (ThenBy vs OrderBy).
    /// </summary>
    public bool IsSecondary { get; init; }
}

/// <summary>
/// Immutable state container for query builder.
/// Used to implement fluent API without mutation.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
internal sealed record QueryState<TEntity> where TEntity : class
{
    /// <summary>
    /// Empty query state with default values.
    /// </summary>
    public static QueryState<TEntity> Empty { get; } = new();

    /// <summary>
    /// Combined filter expressions (ANDed together).
    /// </summary>
    public Expression<Func<TEntity, bool>>? Filter { get; init; }

    /// <summary>
    /// List of include operations with nested ThenIncludes.
    /// </summary>
    public IReadOnlyList<IncludeInfo> Includes { get; init; } = [];

    /// <summary>
    /// List of extension expressions for lazy loading external data.
    /// </summary>
    public IReadOnlyList<ExtensionInfo> Extensions { get; init; } = [];

    /// <summary>
    /// Column projection expression.
    /// </summary>
    public Expression<Func<TEntity, TEntity>>? Select { get; init; }

    /// <summary>
    /// List of ordering operations.
    /// </summary>
    public IReadOnlyList<OrderingInfo> Orderings { get; init; } = [];

    /// <summary>
    /// Number of records to skip.
    /// </summary>
    public int? Skip { get; init; }

    /// <summary>
    /// Number of records to take.
    /// </summary>
    public int? Take { get; init; }

    /// <summary>
    /// How collections loaded by the query are executed.
    /// </summary>
    public QuerySplitting Splitting { get; init; }

    /// <summary>
    /// The full-text conditions (<c>WhereFullText</c>, <c>WhereFreeText</c>), ANDed with <see cref="Filter"/>. The
    /// provider translates them when the query runs, with the context at hand.
    /// </summary>
    public IReadOnlyList<FullTextFilter> FullTextFilters { get; init; } = [];

    /// <summary>
    /// Which soft-deleted <see cref="ISoftDeletable"/> rows the query returns. Default:
    /// <see cref="SoftDeleteBehavior.ExcludeDeleted"/> (the soft-delete query filter applies).
    /// </summary>
    public SoftDeleteBehavior SoftDeleteBehavior { get; init; } = SoftDeleteBehavior.ExcludeDeleted;

    /// <summary>
    /// Creates a new state with updated filter.
    /// </summary>
    public QueryState<TEntity> WithFilter(Expression<Func<TEntity, bool>> predicate)
    {
        var combined = Filter is null
            ? predicate
            : CombineExpressions(Filter, predicate);

        return this with { Filter = combined };
    }

    /// <summary>
    /// Creates a new state with an added full-text condition.
    /// </summary>
    public QueryState<TEntity> WithFullText(FullTextFilter filter)
    {
        var newFilters = new List<FullTextFilter>(FullTextFilters) { filter };
        return this with { FullTextFilters = newFilters };
    }

    /// <summary>
    /// Creates a new state with added include.
    /// </summary>
    public QueryState<TEntity> WithInclude(IncludeInfo include)
    {
        var newIncludes = new List<IncludeInfo>(Includes) { include };
        return this with { Includes = newIncludes };
    }

    /// <summary>
    /// Creates a new state in which <paramref name="replacement"/> takes the place of <paramref name="original"/>
    /// (matched by reference) in <see cref="Includes"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="original"/> is not one of <see cref="Includes"/>.</exception>
    internal QueryState<TEntity> WithReplacedInclude(IncludeInfo original, IncludeInfo replacement)
    {
        var newIncludes = new List<IncludeInfo>(Includes);
        var index = newIncludes.FindIndex(include => ReferenceEquals(include, original));

        if (index < 0)
            throw new InvalidOperationException("ThenInclude must follow an Include of the same query.");

        newIncludes[index] = replacement;
        return this with { Includes = newIncludes };
    }

    /// <summary>
    /// Creates a new state with added extension.
    /// </summary>
    public QueryState<TEntity> WithExtension(ExtensionInfo extension)
    {
        var newExtensions = new List<ExtensionInfo>(Extensions) { extension };
        return this with { Extensions = newExtensions };
    }

    /// <summary>
    /// Creates a new state with select projection.
    /// </summary>
    public QueryState<TEntity> WithSelect(Expression<Func<TEntity, TEntity>> selector)
    {
        return this with { Select = selector };
    }

    /// <summary>
    /// Creates a new state with added ordering.
    /// </summary>
    public QueryState<TEntity> WithOrdering(OrderingInfo ordering)
    {
        var newOrderings = new List<OrderingInfo>(Orderings) { ordering };
        return this with { Orderings = newOrderings };
    }

    /// <summary>
    /// Creates a new state with skip value.
    /// </summary>
    public QueryState<TEntity> WithSkip(int count)
    {
        return this with { Skip = count };
    }

    /// <summary>
    /// Creates a new state with take value.
    /// </summary>
    public QueryState<TEntity> WithTake(int count)
    {
        return this with { Take = count };
    }

    /// <summary>
    /// Creates a new state with the given query splitting.
    /// </summary>
    public QueryState<TEntity> WithSplitting(QuerySplitting splitting)
    {
        return this with { Splitting = splitting };
    }

    /// <summary>
    /// Creates a new state with the given soft-delete behavior.
    /// </summary>
    public QueryState<TEntity> WithSoftDeleteBehavior(SoftDeleteBehavior behavior)
    {
        return this with { SoftDeleteBehavior = behavior };
    }

    /// <summary>
    /// Combines two filter expressions with AND.
    /// </summary>
    private static Expression<Func<TEntity, bool>> CombineExpressions(
        Expression<Func<TEntity, bool>> left,
        Expression<Func<TEntity, bool>> right)
    {
        var parameter = Expression.Parameter(typeof(TEntity), "x");

        var leftBody = ReplaceParameter(left.Body, left.Parameters[0], parameter);
        var rightBody = ReplaceParameter(right.Body, right.Parameters[0], parameter);

        var combined = Expression.AndAlso(leftBody, rightBody);
        return Expression.Lambda<Func<TEntity, bool>>(combined, parameter);
    }

    /// <summary>
    /// Replaces a parameter in an expression.
    /// </summary>
    private static Expression ReplaceParameter(Expression expression, ParameterExpression oldParam, ParameterExpression newParam)
    {
        return new ParameterReplacer(oldParam, newParam).Visit(expression);
    }

    private sealed class ParameterReplacer(ParameterExpression oldParam, ParameterExpression newParam)
        : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
        {
            return node == oldParam ? newParam : base.VisitParameter(node);
        }
    }
}
