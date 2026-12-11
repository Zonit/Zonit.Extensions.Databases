using System.ComponentModel;

namespace Zonit.Extensions.Databases;

/// <summary>
/// The bulk soft delete of a provider's query, which the
/// <see cref="SoftDeleteExtensions.SoftDeleteRangeAsync{TEntity}(IExecutableQuery{TEntity}, CancellationToken)"/>
/// extension calls.
/// </summary>
/// <remarks>
/// <para>Infrastructure for the provider packages (<c>Zonit.Extensions.Databases.SqlServer</c> and
/// <c>.PostgreSql</c>), not an API for applications: it may change in any release. Applications call <c>SoftDeleteRangeAsync</c> on a query, which
/// compiles only for an <see cref="ISoftDeletable"/> entity.</para>
/// <para>A query builder implements this for every entity type, so it cannot carry that constraint: an implementation
/// throws <see cref="InvalidOperationException"/> when <typeparamref name="TEntity"/> does not implement
/// <see cref="ISoftDeletable"/>, before it reads or writes anything. Implement it explicitly, like
/// <see cref="ISoftDeleteProvider{TEntity}"/>.</para>
/// </remarks>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface ISoftDeleteRangeProvider<TEntity> where TEntity : class
{
    /// <summary>
    /// Marks the rows the query selects deleted: the rows <see cref="IExecutableQuery{TEntity}.ToListAsync(CancellationToken)"/>
    /// returns (filter, ordering and paging), skipping those already soft-deleted.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of rows this call marked deleted.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<int> SoftDeleteRangeAsync(CancellationToken cancellationToken);
}
