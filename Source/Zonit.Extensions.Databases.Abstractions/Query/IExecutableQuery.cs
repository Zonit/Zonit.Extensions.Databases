using System.ComponentModel;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// Query ready for execution with terminal operations.
/// This is the final state of a query builder chain.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
public interface IExecutableQuery<TEntity> where TEntity : class
{
    // === SINGLE RESULT ===

    /// <summary>
    /// Gets a single entity matching the query, or null if not found.
    /// Equivalent to FirstOrDefault.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entity or null.</returns>
    Task<TEntity?> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a single entity mapped to DTO, or null if not found.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The DTO or null.</returns>
    Task<TDto?> GetAsync<TDto>(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the first entity matching the query, or null if not found.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The first entity or null.</returns>
    Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the first entity mapped to DTO, or null if not found.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The first DTO or null.</returns>
    Task<TDto?> GetFirstAsync<TDto>(CancellationToken cancellationToken = default);

    // === MULTIPLE RESULTS ===

    /// <summary>
    /// Gets all entities matching the query.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entities; an empty list, never <see langword="null"/>, when no rows match.</returns>
    Task<IReadOnlyList<TEntity>> ToListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all entities matching the query, mapped to DTOs.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The DTOs; an empty list, never <see langword="null"/>, when no rows match.</returns>
    Task<IReadOnlyList<TDto>> ToListAsync<TDto>(CancellationToken cancellationToken = default);

    /// <summary>
    /// Projects the entities matching the query, for example to an anonymous type:
    /// <c>ToListAsync(b =&gt; new { b.Id, b.Name })</c>. The projection runs in the database.
    /// </summary>
    /// <typeparam name="TResult">The projection result type.</typeparam>
    /// <param name="selector">The projection expression.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The projected results; an empty list, never <see langword="null"/>, when no rows match.</returns>
    Task<IReadOnlyList<TResult>> ToListAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        CancellationToken cancellationToken = default);

    // === REMOVED IN 11.0 ===
    // The 1.1.x list methods returned null for no rows. Their replacements return an empty list, so a call site that
    // checks for null (`?? []`, `is null`) would keep compiling with a silently changed meaning. They are kept only as
    // compile errors that name the replacement (and, for code compiled against 1.1.x, return an empty list).

    /// <summary>Removed in 11.0: use <see cref="ToListAsync(CancellationToken)"/>.</summary>
    [Obsolete("GetListAsync returned null when no rows matched. Use ToListAsync(), which returns an empty list instead, and remove '?? []' and null checks on its result.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<IReadOnlyList<TEntity>> GetListAsync(CancellationToken cancellationToken = default)
        => ToListAsync(cancellationToken);

    /// <summary>Removed in 11.0: use <see cref="ToListAsync{TDto}(CancellationToken)"/>.</summary>
    [Obsolete("GetListAsync<TDto> returned null when no rows matched. Use ToListAsync<TDto>(), which returns an empty list instead, and remove '?? []' and null checks on its result.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<IReadOnlyList<TDto>> GetListAsync<TDto>(CancellationToken cancellationToken = default)
        => ToListAsync<TDto>(cancellationToken);

    /// <summary>Removed in 11.0: use <see cref="ToListAsync{TResult}(Expression{Func{TEntity, TResult}}, CancellationToken)"/>.</summary>
    [Obsolete("SelectAsync returned null when no rows matched. Use ToListAsync(selector), which returns an empty list instead, and remove '?? []' and null checks on its result.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<IReadOnlyList<TResult>> SelectAsync<TResult>(
        Expression<Func<TEntity, TResult>> selector,
        CancellationToken cancellationToken = default)
        => ToListAsync(selector, cancellationToken);

    // === AGGREGATES ===

    /// <summary>
    /// Checks if any entities match the query.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if at least one entity matches.</returns>
    Task<bool> AnyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts entities matching the query.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of matching entities.</returns>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    // === BULK OPERATIONS ===

    /// <summary>
    /// Updates the entities the query selects: those matching the filter, after the ordering and the paging
    /// (<c>OrderBy</c>, <c>Skip</c>, <c>Take</c>), the same rows <see cref="ToListAsync(CancellationToken)"/> returns.
    /// </summary>
    /// <remarks>
    /// Paging without an ordering selects an arbitrary page, as in reads: order the query to choose the rows.
    /// Up to 1.1.4 the ordering and the paging were ignored and every entity matching the filter was updated.
    /// Soft-deleted rows are updated only with <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, as for reads.
    /// The rows are loaded and change-tracked: only the columns <paramref name="updateAction"/> changes are written, and
    /// only for the rows it changes. Up to 1.1.x every column of every selected row was written, which overwrote
    /// concurrent changes to other columns.
    /// </remarks>
    /// <param name="updateAction">Action to apply to each entity.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of rows the action changed, or null if none.</returns>
    Task<int?> UpdateRangeAsync(Action<TEntity> updateAction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the entities the query selects: those matching the filter, after the ordering and the paging
    /// (<c>OrderBy</c>, <c>Skip</c>, <c>Take</c>). A hard delete (the default) runs one EF Core <c>ExecuteDeleteAsync</c>;
    /// <see cref="DeleteMode.Soft"/> marks the rows deleted instead.
    /// </summary>
    /// <remarks>
    /// <para>Paging without an ordering selects an arbitrary page, as in reads: order the query to choose the rows.
    /// Up to 1.1.4 the ordering and the paging were ignored and every entity matching the filter was deleted.</para>
    /// <para><b>Hard</b>: a permanent delete in the database without loading the rows, also of soft-deleted
    /// <see cref="ISoftDeletable"/> rows that match (the soft-delete query filter is bypassed).
    /// <c>OnlyDeleted().DeleteRangeAsync()</c> purges only the soft-deleted rows.</para>
    /// <para><b>Soft</b>: selects the rows <see cref="ToListAsync(CancellationToken)"/> returns, loads them, sets
    /// DeletedAt and calls OnSoftDelete on each that is not deleted yet, and saves only what that changed. Rows that are
    /// already deleted (selected with <c>WithDeleted()</c>) keep their DeletedAt.</para>
    /// </remarks>
    /// <param name="mode">
    /// <see cref="DeleteMode.Hard"/> (default) removes the rows; <see cref="DeleteMode.Soft"/> marks them deleted and
    /// needs an <see cref="ISoftDeletable"/> entity.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of entities deleted (removed, or marked deleted by this call).</returns>
    /// <exception cref="ArgumentException"><paramref name="mode"/> is <see cref="DeleteMode.Soft"/> and <typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<int> DeleteRangeAsync(DeleteMode mode = DeleteMode.Hard, CancellationToken cancellationToken = default);

    /// <summary>
    /// Permanently deletes the entities the query selects; the same as
    /// <see cref="DeleteRangeAsync(DeleteMode, CancellationToken)"/> with <see cref="DeleteMode.Hard"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted entities.</returns>
    Task<int> DeleteRangeAsync(CancellationToken cancellationToken);
}
