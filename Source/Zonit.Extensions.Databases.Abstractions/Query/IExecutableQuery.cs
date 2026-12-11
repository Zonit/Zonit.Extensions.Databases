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
    /// The first entity matching the query, or <see langword="null"/> when none matches, as LINQ's
    /// <c>FirstOrDefault</c>. Order the query when more than one row can match: without an order the database picks
    /// the row.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The entity or null.</returns>
    Task<TEntity?> FirstOrDefaultAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="FirstOrDefaultAsync(CancellationToken)"/> mapped to <typeparamref name="TDto"/> by the
    /// registered <see cref="IMappingService"/>.
    /// </summary>
    /// <typeparam name="TDto">The DTO type to map to.</typeparam>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The DTO or null.</returns>
    Task<TDto?> FirstOrDefaultAsync<TDto>(CancellationToken cancellationToken = default);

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
    // GetAsync and GetFirstAsync were one operation under two names; it is FirstOrDefaultAsync, as in LINQ.

    /// <summary>Removed in 11.0: use <see cref="FirstOrDefaultAsync(CancellationToken)"/>.</summary>
    [Obsolete("GetAsync is FirstOrDefaultAsync() in 11.0: the same query (the first matching row, or null). Rename the call.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<TEntity?> GetAsync(CancellationToken cancellationToken = default)
        => FirstOrDefaultAsync(cancellationToken);

    /// <summary>Removed in 11.0: use <see cref="FirstOrDefaultAsync{TDto}(CancellationToken)"/>.</summary>
    [Obsolete("GetAsync<TDto> is FirstOrDefaultAsync<TDto>() in 11.0: the same query (the first matching row, or null). Rename the call.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<TDto?> GetAsync<TDto>(CancellationToken cancellationToken = default)
        => FirstOrDefaultAsync<TDto>(cancellationToken);

    /// <summary>Removed in 11.0: use <see cref="FirstOrDefaultAsync(CancellationToken)"/>.</summary>
    [Obsolete("GetFirstAsync is FirstOrDefaultAsync() in 11.0: the same query (the first matching row, or null). Rename the call.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<TEntity?> GetFirstAsync(CancellationToken cancellationToken = default)
        => FirstOrDefaultAsync(cancellationToken);

    /// <summary>Removed in 11.0: use <see cref="FirstOrDefaultAsync{TDto}(CancellationToken)"/>.</summary>
    [Obsolete("GetFirstAsync<TDto> is FirstOrDefaultAsync<TDto>() in 11.0: the same query (the first matching row, or null). Rename the call.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    Task<TDto?> GetFirstAsync<TDto>(CancellationToken cancellationToken = default)
        => FirstOrDefaultAsync<TDto>(cancellationToken);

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
    /// <returns>Number of rows the action changed; 0 when it changed none (up to 11.0.0-preview.1: <see langword="null"/>).</returns>
    Task<int> UpdateRangeAsync(Action<TEntity> updateAction, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the entities the query selects: those matching the filter, after the ordering and the paging
    /// (<c>OrderBy</c>, <c>Skip</c>, <c>Take</c>). Runs one EF Core <c>ExecuteDeleteAsync</c>, a permanent delete in
    /// the database without loading the rows, also for <see cref="ISoftDeletable"/> entities.
    /// </summary>
    /// <remarks>
    /// <para>Paging without an ordering selects an arbitrary page, as in reads: order the query to choose the rows.
    /// Up to 1.1.4 the ordering and the paging were ignored and every entity matching the filter was deleted.</para>
    /// <para>Soft-deleted <see cref="ISoftDeletable"/> rows that match are deleted too (the soft-delete query filter is
    /// bypassed). <c>OnlyDeleted().DeleteRangeAsync()</c> purges only the soft-deleted rows. To mark the rows deleted
    /// instead, use <see cref="SoftDeleteExtensions.SoftDeleteRangeAsync{TEntity}(IExecutableQuery{TEntity}, CancellationToken)"/>.</para>
    /// </remarks>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted entities.</returns>
    Task<int> DeleteRangeAsync(CancellationToken cancellationToken = default);
}
