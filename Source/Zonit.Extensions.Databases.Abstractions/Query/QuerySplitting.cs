namespace Zonit.Extensions.Databases;

/// <summary>
/// How a query that loads related collections (a collection <c>Include</c>, or a collection in a projection) is executed.
/// </summary>
/// <remarks>
/// Only collections are affected: a query that loads none runs as one SQL statement whatever is chosen.
/// </remarks>
public enum QuerySplitting
{
    /// <summary>
    /// The repository decides, on every provider: the context's <c>UseQuerySplittingBehavior</c> when one is
    /// configured, otherwise a split query when the query loads a collection.
    /// </summary>
    Default = 0,

    /// <summary>
    /// One SQL statement with JOINs: a consistent snapshot, but the parent columns are repeated for every child row,
    /// and loading several collections multiplies the rows (cartesian explosion).
    /// </summary>
    SingleQuery = 1,

    /// <summary>
    /// One SQL statement for the root entities and one per loaded collection. Avoids the duplicated rows, but the
    /// statements read the data at different moments: if it changes in between so that the rows can no longer be
    /// matched, EF Core 11 throws <c>DbQueryConcurrencyException</c>.
    /// </summary>
    SplitQuery = 2
}
