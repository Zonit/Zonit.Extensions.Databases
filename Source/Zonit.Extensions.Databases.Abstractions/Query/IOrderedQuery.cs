using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Query with primary ordering that can add secondary ordering with ThenBy.
/// Prevents OrderBy().OrderBy() - use ThenBy instead.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
public interface IOrderedQuery<TEntity> : IPageableQuery<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Adds secondary ascending ordering.
    /// </summary>
    /// <typeparam name="TKey">The type of the key to order by.</typeparam>
    /// <param name="keySelector">Expression to select the ordering key.</param>
    /// <returns>Ordered query for additional ThenBy calls.</returns>
    IOrderedQuery<TEntity> ThenBy<TKey>(Expression<Func<TEntity, TKey>> keySelector);

    /// <summary>
    /// Adds secondary descending ordering.
    /// </summary>
    /// <typeparam name="TKey">The type of the key to order by.</typeparam>
    /// <param name="keySelector">Expression to select the ordering key.</param>
    /// <returns>Ordered query for additional ThenBy calls.</returns>
    IOrderedQuery<TEntity> ThenByDescending<TKey>(Expression<Func<TEntity, TKey>> keySelector);

    // === PAGES ===

    /// <summary>
    /// Reads one page and the total row count: <paramref name="pageNumber"/> 1 is the first <paramref name="pageSize"/>
    /// rows of the ordering.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two statements: a <c>COUNT</c> of the rows the query selects, then the page (none when the page is past the
    /// end). The primary key is added as the last ordering, so rows with equal keys keep one order and no row appears
    /// on two pages. A page nearer the end is read in the reverse order from the end, which skips fewer rows.
    /// </para>
    /// <para>
    /// The two statements are not one snapshot: a row added or removed between them can move a row across a page
    /// boundary or make the page differ from <see cref="Page{T}.TotalCount"/>. When that matters, read the page in a
    /// repository method inside a transaction with snapshot isolation.
    /// </para>
    /// </remarks>
    /// <param name="pageNumber">The 1-based page number. A page past the end has no rows and the right counts.</param>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageNumber"/> or <paramref name="pageSize"/> is
    /// less than 1.</exception>
    Task<Page<TEntity>> ToPageAsync(int pageNumber, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one page mapped to <typeparamref name="TDto"/>, as <c>ToListAsync&lt;TDto&gt;</c> maps a list. See
    /// <see cref="ToPageAsync(int, int, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="TDto">The type the rows are mapped to.</typeparam>
    /// <param name="pageNumber">The 1-based page number.</param>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageNumber"/> or <paramref name="pageSize"/> is
    /// less than 1.</exception>
    Task<Page<TDto>> ToPageAsync<TDto>(int pageNumber, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads one page projected in the database with <paramref name="selector"/>. See
    /// <see cref="ToPageAsync(int, int, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="TResult">The projected type.</typeparam>
    /// <param name="selector">The projection, translated to SQL.</param>
    /// <param name="pageNumber">The 1-based page number.</param>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageNumber"/> or <paramref name="pageSize"/> is
    /// less than 1.</exception>
    Task<Page<TResult>> ToPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the last page, numbered as <see cref="ToPageAsync(int, int, CancellationToken)"/> numbers it, without a
    /// count beforehand: ordered oldest first, the newest rows. It can hold fewer than <paramref name="pageSize"/>
    /// rows; with no rows it is page 1, empty.
    /// </summary>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The last page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is less than 1.</exception>
    Task<Page<TEntity>> ToLastPageAsync(int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the last page mapped to <typeparamref name="TDto"/>. See
    /// <see cref="ToLastPageAsync(int, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="TDto">The type the rows are mapped to.</typeparam>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The last page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is less than 1.</exception>
    Task<Page<TDto>> ToLastPageAsync<TDto>(int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the last page projected in the database with <paramref name="selector"/>. See
    /// <see cref="ToLastPageAsync(int, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="TResult">The projected type.</typeparam>
    /// <param name="selector">The projection, translated to SQL.</param>
    /// <param name="pageSize">The most rows a page holds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The last page.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageSize"/> is less than 1.</exception>
    Task<Page<TResult>> ToLastPageAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        int pageSize,
        CancellationToken cancellationToken = default);
}
