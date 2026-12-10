using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Query with pending Include that can chain ThenInclude for nested navigation properties.
/// Follows EF Core's Include/ThenInclude pattern.
/// </summary>
/// <remarks>
/// After a collection navigation (for example <c>Include(b => b.Posts)</c> with a <c>List&lt;Post&gt;</c> property),
/// <c>ThenInclude(p => p.Comments)</c> binds to
/// <see cref="IncludableQueryExtensions.ThenInclude{TEntity, TPreviousProperty, TProperty}"/> and continues from the
/// elements, as in EF Core.
/// </remarks>
/// <typeparam name="TEntity">The root entity type being queried.</typeparam>
/// <typeparam name="TProperty">The type of the included navigation property.</typeparam>
public interface IIncludableQuery<TEntity, TProperty> : IFilterableQuery<TEntity>, IThenIncludableQuery<TEntity, TProperty>
    where TEntity : class
{
    /// <summary>
    /// Includes a nested navigation property from the previously included entity.
    /// </summary>
    /// <typeparam name="TNext">The type of the nested navigation property.</typeparam>
    /// <param name="navigationPropertyPath">Expression to select the nested property.</param>
    /// <returns>Includable query for further ThenInclude chaining.</returns>
    IIncludableQuery<TEntity, TNext> ThenInclude<TNext>(
        Expression<Func<TProperty, TNext?>> navigationPropertyPath);

    /// <summary>
    /// Includes a nested collection navigation property from the previously included entity.
    /// </summary>
    /// <typeparam name="TNext">The element type of the nested collection.</typeparam>
    /// <param name="navigationPropertyPath">Expression to select the nested collection.</param>
    /// <returns>Includable query for further ThenInclude chaining.</returns>
    IIncludableQuery<TEntity, TNext> ThenInclude<TNext>(
        Expression<Func<TProperty, IEnumerable<TNext>?>> navigationPropertyPath);
}
