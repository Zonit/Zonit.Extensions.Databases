namespace Zonit.Extensions.Databases;

/// <summary>
/// Non-generic base interface for database extensions.
/// Used for AOT-safe service resolution without MakeGenericType.
/// </summary>
public interface IDatabaseExtension
{
    /// <summary>
    /// Loads the extension data for the specified entity ID.
    /// </summary>
    /// <param name="id">The foreign key value to load data for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded extension data as object, or null if not found.</returns>
    Task<object?> InitializeAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the extension data for several ids at once. The query calls this once per <c>.Extension(...)</c> for all
    /// the rows it returned, with each id once.
    /// </summary>
    /// <param name="ids">The distinct foreign key values to load data for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The data found, by id; an id that is not found is left out.</returns>
    async Task<IReadOnlyDictionary<Guid, object>> InitializeManyAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, object>(ids.Count);

        foreach (var id in ids)
        {
            if (await InitializeAsync(id, cancellationToken).ConfigureAwait(false) is { } value)
                result[id] = value;
        }

        return result;
    }
}

/// <summary>
/// Interface for loading external/computed data for entity properties.
/// Used by Extension() method in query builder.
/// Implement this interface to load data from external APIs, microservices, or computed values.
/// </summary>
/// <typeparam name="TExtension">The type of the extension data to load.</typeparam>
/// <example>
/// <code>
/// public class UserExtension : IDatabaseExtension&lt;UserModel&gt;
/// {
///     private readonly IUserApiClient _userApi;
///     
///     public UserExtension(IUserApiClient userApi) => _userApi = userApi;
///     
///     public async Task&lt;UserModel?&gt; InitializeAsync(Guid id, CancellationToken ct)
///     {
///         return await _userApi.GetUserAsync(id, ct);
///     }
/// }
/// 
/// // Usage in query:
/// var blogs = await _blogRepository.AsQuery()
///     .Extension(x => x.Author)  // Loads Author from external service
///     .ToListAsync();
/// </code>
/// <para>
/// A query calls <see cref="InitializeManyAsync"/> once per <c>.Extension(...)</c> for all its rows. By default it
/// calls <see cref="InitializeAsync"/> for each distinct id in turn; implement it to load a page in one request:
/// </para>
/// <code>
/// public async Task&lt;IReadOnlyDictionary&lt;Guid, UserModel&gt;&gt; InitializeManyAsync(
///     IReadOnlyCollection&lt;Guid&gt; ids, CancellationToken ct = default)
/// {
///     var users = await _userApi.GetUsersAsync(ids, ct);
///     return users.ToDictionary(u =&gt; u.Id);
/// }
/// </code>
/// </example>
public interface IDatabaseExtension<TExtension> : IDatabaseExtension where TExtension : class
{
    /// <summary>
    /// Loads the extension data for the specified entity ID.
    /// </summary>
    /// <param name="id">The foreign key value to load data for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded extension data, or null if not found.</returns>
    new Task<TExtension?> InitializeAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads the extension data for several ids at once. The query calls this once per <c>.Extension(...)</c> for all
    /// the rows it returned, with each id once. The default calls <see cref="InitializeAsync(Guid, CancellationToken)"/>
    /// for each id in turn; implement it to load them in one request.
    /// </summary>
    /// <param name="ids">The distinct foreign key values to load data for.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The data found, by id; an id that is not found is left out.</returns>
    new async Task<IReadOnlyDictionary<Guid, TExtension>> InitializeManyAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, TExtension>(ids.Count);

        foreach (var id in ids)
        {
            if (await InitializeAsync(id, cancellationToken).ConfigureAwait(false) is { } value)
                result[id] = value;
        }

        return result;
    }

    /// <inheritdoc />
    async Task<object?> IDatabaseExtension.InitializeAsync(Guid id, CancellationToken cancellationToken)
        => await InitializeAsync(id, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    async Task<IReadOnlyDictionary<Guid, object>> IDatabaseExtension.InitializeManyAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        var loaded = await InitializeManyAsync(ids, cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<Guid, object>(loaded.Count);

        foreach (var (id, value) in loaded)
            result[id] = value;

        return result;
    }
}
