namespace Zonit.Extensions.Databases;

/// <summary>
/// Soft delete: marks rows deleted (sets <see cref="ISoftDeletable.DeletedAt"/> and calls
/// <see cref="ISoftDeletable.OnSoftDelete"/>) instead of removing them, as <c>DeleteAsync</c> and
/// <c>DeleteRangeAsync</c> do.
/// </summary>
/// <remarks>
/// <para>These methods exist only for entities that implement <see cref="ISoftDeletable"/>: on any other entity a call
/// does not compile. Reads hide soft-deleted rows (the <see cref="SoftDeleteQueryFilter.Name"/> query filter);
/// <c>WithDeleted()</c> and <c>OnlyDeleted()</c> show them, and <c>RestoreAsync</c> clears
/// <see cref="ISoftDeletable.DeletedAt"/>.</para>
/// <para>They call the provider through <see cref="ISoftDeleteProvider{TEntity}"/> and
/// <see cref="ISoftDeleteRangeProvider{TEntity}"/>, which the repositories and queries of
/// <c>Zonit.Extensions.Databases.SqlServer</c> and <c>Zonit.Extensions.Databases.PostgreSql</c> implement. On another
/// implementation of the repository or query interfaces they throw <see cref="NotSupportedException"/>.</para>
/// </remarks>
public static class SoftDeleteExtensions
{
    /// <summary>
    /// Soft-deletes an entity: sets DeletedAt, calls OnSoftDelete and saves what that changed.
    /// </summary>
    /// <remarks>
    /// Writes only DeletedAt and what <see cref="ISoftDeletable.OnSoftDelete"/> changes in the entity or its owned
    /// types, not every column with the values the entity was read with. The row stays in the table.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="repository">The repository.</param>
    /// <param name="entity">The entity to soft-delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// True if the entity was marked deleted; false if its DeletedAt is already set, its row is already soft-deleted or
    /// does not exist. A row keeps its first DeletedAt.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> or <paramref name="entity"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The repository does not implement <see cref="ISoftDeleteProvider{TEntity}"/>.</exception>
    public static Task<bool> SoftDeleteAsync<TEntity>(
        this IDatabaseRepository<TEntity> repository,
        TEntity entity,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
        => Provider(repository).SoftDeleteAsync(entity, cancellationToken);

    /// <summary>
    /// Soft-deletes the entity with this integer ID: sets DeletedAt, calls OnSoftDelete and saves what that changed.
    /// </summary>
    /// <remarks>
    /// A row that is already soft-deleted is found too: the call returns <see langword="false"/> and keeps its
    /// DeletedAt.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="repository">The repository.</param>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was marked deleted; false if it does not exist or is already soft-deleted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The repository does not implement <see cref="ISoftDeleteProvider{TEntity}"/>.</exception>
    public static Task<bool> SoftDeleteAsync<TEntity>(
        this IDatabaseRepository<TEntity> repository,
        int id,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
        => Provider(repository).SoftDeleteAsync(id, cancellationToken);

    /// <summary>
    /// Soft-deletes the entity with this GUID ID: sets DeletedAt, calls OnSoftDelete and saves what that changed.
    /// </summary>
    /// <remarks>
    /// A row that is already soft-deleted is found too: the call returns <see langword="false"/> and keeps its
    /// DeletedAt.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="repository">The repository.</param>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was marked deleted; false if it does not exist or is already soft-deleted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The repository does not implement <see cref="ISoftDeleteProvider{TEntity}"/>.</exception>
    public static Task<bool> SoftDeleteAsync<TEntity>(
        this IDatabaseRepository<TEntity> repository,
        Guid id,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
        => Provider(repository).SoftDeleteAsync(id, cancellationToken);

    /// <summary>
    /// Restores the soft-deleted entity with this integer ID: clears DeletedAt.
    /// </summary>
    /// <remarks>
    /// The row is looked up by its primary key ignoring only the <see cref="SoftDeleteQueryFilter.Name"/> filter, so
    /// other query filters (for example a tenant filter) still apply. Only DeletedAt is written.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="repository">The repository.</param>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was restored; false if it does not exist or is not deleted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The repository does not implement <see cref="ISoftDeleteProvider{TEntity}"/>.</exception>
    public static Task<bool> RestoreAsync<TEntity>(
        this IDatabaseRepository<TEntity> repository,
        int id,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
        => Provider(repository).RestoreAsync(id, cancellationToken);

    /// <summary>
    /// Restores the soft-deleted entity with this GUID ID: clears DeletedAt.
    /// </summary>
    /// <remarks>
    /// The row is looked up by its primary key ignoring only the <see cref="SoftDeleteQueryFilter.Name"/> filter, so
    /// other query filters (for example a tenant filter) still apply. Only DeletedAt is written.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="repository">The repository.</param>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the entity was restored; false if it does not exist or is not deleted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The repository does not implement <see cref="ISoftDeleteProvider{TEntity}"/>.</exception>
    public static Task<bool> RestoreAsync<TEntity>(
        this IDatabaseRepository<TEntity> repository,
        Guid id,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
        => Provider(repository).RestoreAsync(id, cancellationToken);

    /// <summary>
    /// Soft-deletes the entities the query selects: those matching the filter, after the ordering and the paging
    /// (<c>OrderBy</c>, <c>Skip</c>, <c>Take</c>), the same rows
    /// <see cref="IExecutableQuery{TEntity}.ToListAsync(CancellationToken)"/> returns.
    /// </summary>
    /// <remarks>
    /// <para>Paging without an ordering selects an arbitrary page, as in reads: order the query to choose the rows.</para>
    /// <para>The selected rows are loaded; each that is not deleted yet gets DeletedAt and its OnSoftDelete call, and only
    /// what that changed is saved (nothing when no row changed). OnSoftDelete is code in the entity, so this cannot run
    /// as one <c>UPDATE</c> the way <see cref="IExecutableQuery{TEntity}.DeleteRangeAsync(CancellationToken)"/> runs as
    /// one <c>DELETE</c>.</para>
    /// <para>Soft-deleted rows are selected only with <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, as in reads, so a page
    /// counts only rows that are not deleted yet. Rows that are already deleted keep their DeletedAt and are not
    /// counted.</para>
    /// </remarks>
    /// <typeparam name="TEntity">The entity type; it has to implement <see cref="ISoftDeletable"/>.</typeparam>
    /// <param name="query">The query that selects the rows.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of entities this call marked deleted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="query"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">The query does not implement <see cref="ISoftDeleteRangeProvider{TEntity}"/>.</exception>
    public static Task<int> SoftDeleteRangeAsync<TEntity>(
        this IExecutableQuery<TEntity> query,
        CancellationToken cancellationToken = default)
        where TEntity : class, ISoftDeletable
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query is not ISoftDeleteRangeProvider<TEntity> provider)
            throw NotSupported(query, "ISoftDeleteRangeProvider<TEntity>");

        return provider.SoftDeleteRangeAsync(cancellationToken);
    }

    private static ISoftDeleteProvider<TEntity> Provider<TEntity>(IDatabaseRepository<TEntity> repository)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(repository);

        return repository as ISoftDeleteProvider<TEntity>
            ?? throw NotSupported(repository, "ISoftDeleteProvider<TEntity>");
    }

    private static NotSupportedException NotSupported(object implementation, string hook) => new(
        $"{implementation.GetType().Name} does not support soft delete: it does not implement {hook}. "
        + "The repositories and queries of Zonit.Extensions.Databases.SqlServer and .PostgreSql do.");
}
