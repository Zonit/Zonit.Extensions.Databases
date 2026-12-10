using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// EF Core style ThenInclude for collection navigations.
/// </summary>
public static class IncludableQueryExtensions
{
    /// <summary>
    /// Includes a navigation of the elements of the previously included collection, like EF Core's
    /// <c>ThenInclude</c> after a collection:
    /// <code>repo.Include(b => b.Posts).ThenInclude(p => p.Comments)</code>
    /// </summary>
    /// <remarks>
    /// The instance method <c>IIncludableQuery&lt;TEntity, TProperty&gt;.ThenInclude</c> takes the included property
    /// itself (here <c>List&lt;Post&gt;</c>). The compiler uses this extension only when that instance method does not
    /// apply, so existing calls bind as before.
    /// </remarks>
    /// <typeparam name="TEntity">The root entity type being queried.</typeparam>
    /// <typeparam name="TPreviousProperty">The element type of the previously included collection.</typeparam>
    /// <typeparam name="TProperty">The type of the nested navigation property.</typeparam>
    /// <param name="source">The query whose last include is a collection navigation.</param>
    /// <param name="navigationPropertyPath">Expression to select the nested property from an element.</param>
    /// <returns>Includable query for further ThenInclude chaining.</returns>
    public static IIncludableQuery<TEntity, TProperty> ThenInclude<TEntity, TPreviousProperty, TProperty>(
        this IThenIncludableQuery<TEntity, IEnumerable<TPreviousProperty>> source,
        Expression<Func<TPreviousProperty, TProperty?>> navigationPropertyPath)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(navigationPropertyPath);

        return source.ThenIncludeElement<TPreviousProperty, TProperty>(navigationPropertyPath);
    }
}
