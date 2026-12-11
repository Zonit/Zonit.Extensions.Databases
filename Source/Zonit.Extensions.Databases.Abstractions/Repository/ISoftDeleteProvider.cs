using System.ComponentModel;

namespace Zonit.Extensions.Databases;

/// <summary>
/// The soft delete and restore of a provider's repository, which the
/// <see cref="SoftDeleteExtensions.SoftDeleteAsync{TEntity}(IDatabaseRepository{TEntity}, TEntity, CancellationToken)"/>
/// and <see cref="SoftDeleteExtensions.RestoreAsync{TEntity}(IDatabaseRepository{TEntity}, int, CancellationToken)"/>
/// extensions call.
/// </summary>
/// <remarks>
/// <para>Infrastructure for the provider packages (<c>Zonit.Extensions.Databases.SqlServer</c> and
/// <c>.PostgreSql</c>), not an API for applications: it may change in any release. Applications call <c>SoftDeleteAsync</c> and <c>RestoreAsync</c> on an
/// <see cref="IDatabaseRepository{TEntity}"/>, which compile only for an <see cref="ISoftDeletable"/> entity.</para>
/// <para>A repository implements this for every entity type, so it cannot carry that constraint: an implementation
/// throws <see cref="InvalidOperationException"/> when <typeparamref name="TEntity"/> does not implement
/// <see cref="ISoftDeletable"/>, before it reads or writes anything. Implement it explicitly, so the unconstrained
/// methods are not members of the repository class and calls on it bind to the extensions.</para>
/// </remarks>
/// <typeparam name="TEntity">The entity type of the repository.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface ISoftDeleteProvider<TEntity> where TEntity : class
{
    /// <summary>
    /// Marks the entity deleted: sets <see cref="ISoftDeletable.DeletedAt"/>, calls
    /// <see cref="ISoftDeletable.OnSoftDelete"/> and saves what that changed.
    /// </summary>
    /// <param name="entity">The entity to soft-delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see langword="true"/> if a row was written; <see langword="false"/> if the entity's DeletedAt is set, or its row
    /// is already soft-deleted or does not exist (the row keeps its first DeletedAt).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="entity"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> SoftDeleteAsync(TEntity entity, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the entity with this integer ID deleted.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the row was marked; <see langword="false"/> if it does not exist or is already soft-deleted.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> SoftDeleteAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the entity with this GUID ID deleted.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the row was marked; <see langword="false"/> if it does not exist or is already soft-deleted.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> SoftDeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Restores the soft-deleted entity with this integer ID: clears <see cref="ISoftDeletable.DeletedAt"/>.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the row was restored; <see langword="false"/> if it does not exist or is not deleted.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> RestoreAsync(int id, CancellationToken cancellationToken);

    /// <summary>
    /// Restores the soft-deleted entity with this GUID ID: clears <see cref="ISoftDeletable.DeletedAt"/>.
    /// </summary>
    /// <param name="id">The entity ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if the row was restored; <see langword="false"/> if it does not exist or is not deleted.</returns>
    /// <exception cref="InvalidOperationException"><typeparamref name="TEntity"/> does not implement <see cref="ISoftDeletable"/>.</exception>
    Task<bool> RestoreAsync(Guid id, CancellationToken cancellationToken);
}
