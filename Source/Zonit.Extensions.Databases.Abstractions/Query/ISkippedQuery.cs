namespace Zonit.Extensions.Databases;

/// <summary>
/// Query after Skip that can only Take or execute.
/// Prevents Skip().Skip() anti-pattern.
/// </summary>
/// <typeparam name="TEntity">The entity type being queried.</typeparam>
public interface ISkippedQuery<TEntity> : IExecutableQuery<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Takes N records after skipping.
    /// </summary>
    /// <param name="count">
    /// Number of records to take. Zero is allowed and gives an empty result, the same as a query that matches no rows
    /// (for example <c>ToListAsync</c> returns an empty list and <c>CountAsync</c> returns 0); the database is
    /// not queried.
    /// </param>
    /// <returns>Executable query.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    IExecutableQuery<TEntity> Take(int count);
}
