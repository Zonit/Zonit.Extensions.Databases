using System.ComponentModel;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Covariant view of an <see cref="IIncludableQuery{TEntity, TProperty}"/>. It lets
/// <see cref="IncludableQueryExtensions.ThenInclude{TEntity, TPreviousProperty, TProperty}"/> continue an include from the
/// elements of a collection navigation, the way EF Core does:
/// <code>repo.Include(b => b.Posts).ThenInclude(p => p.Comments)</code>
/// where <c>Posts</c> is a <c>List&lt;Post&gt;</c> or any other <c>IEnumerable&lt;Post&gt;</c>.
/// </summary>
/// <typeparam name="TEntity">The root entity type being queried.</typeparam>
/// <typeparam name="TProperty">The type of the included navigation property.</typeparam>
public interface IThenIncludableQuery<TEntity, out TProperty>
    where TEntity : class
{
    /// <summary>
    /// Includes a navigation of the elements of the previously included collection.
    /// Use <see cref="IncludableQueryExtensions.ThenInclude{TEntity, TPreviousProperty, TProperty}"/> instead of calling
    /// this directly.
    /// </summary>
    /// <typeparam name="TElement">The element type of the previously included collection.</typeparam>
    /// <typeparam name="TNext">The type of the nested navigation property.</typeparam>
    /// <param name="navigationPropertyPath">Expression to select the nested property from an element.</param>
    /// <returns>Includable query for further ThenInclude chaining.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    IIncludableQuery<TEntity, TNext> ThenIncludeElement<TElement, TNext>(
        Expression<Func<TElement, TNext?>> navigationPropertyPath)
        => throw new NotSupportedException(
            $"{GetType().Name} does not support ThenInclude on the elements of a collection navigation.");
}
