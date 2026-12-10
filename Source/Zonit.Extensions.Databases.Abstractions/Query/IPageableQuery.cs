namespace Zonit.Extensions.Databases;

/// <summary>
/// Query that can be paginated with Skip and Take.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
public interface IPageableQuery<TEntity> : IExecutableQuery<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Skips N records. Must be followed by Take() or execution.
    /// Cannot be called twice (returns ISkippedQuery without Skip method).
    /// </summary>
    /// <param name="count">Number of records to skip.</param>
    /// <returns>Query that can Take or execute.</returns>
    ISkippedQuery<TEntity> Skip(int count);

    /// <summary>
    /// Takes N records. Cannot be called after Skip (use ISkippedQuery.Take instead).
    /// </summary>
    /// <param name="count">
    /// Number of records to take. Zero is allowed and gives an empty result, the same as a query that matches no rows
    /// (for example <c>GetListAsync</c> returns <see langword="null"/> and <c>CountAsync</c> returns 0); the database is
    /// not queried.
    /// </param>
    /// <returns>Executable query (no more pagination allowed).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    IExecutableQuery<TEntity> Take(int count);
}
