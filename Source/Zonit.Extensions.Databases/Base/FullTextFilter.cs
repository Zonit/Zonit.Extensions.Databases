using System.Linq.Expressions;

namespace Zonit.Extensions.Databases;

/// <summary>
/// The kind of full-text condition.
/// </summary>
internal enum FullTextMode
{
    /// <summary>
    /// <c>WhereFullText</c>: the provider's precise search syntax (SQL Server <c>CONTAINS</c>, PostgreSQL
    /// <c>websearch_to_tsquery</c>).
    /// </summary>
    Search,

    /// <summary>
    /// <c>WhereFreeText</c>: plain words matched by meaning (SQL Server <c>FREETEXT</c>, PostgreSQL
    /// <c>plainto_tsquery</c>).
    /// </summary>
    FreeText,
}

/// <summary>
/// A full-text condition of a query, kept until the query runs so the provider can translate it with the context
/// (PostgreSQL reads the application's text search configuration from the context options).
/// </summary>
/// <param name="Selector">The text column, a lambda from the entity to a <see cref="string"/>.</param>
/// <param name="Term">What to search for. Sent as a parameter.</param>
/// <param name="Mode">The kind of condition.</param>
/// <param name="Configuration">
/// The PostgreSQL text search configuration of this call (<c>english</c>, <c>simple</c>, ...), or
/// <see langword="null"/> for the context's. SQL Server has no such setting and rejects a value.
/// </param>
internal sealed record FullTextFilter(LambdaExpression Selector, string Term, FullTextMode Mode, string? Configuration);

/// <summary>
/// Adds a full-text condition with a per-call text search configuration. The query builders implement it; the PostgreSQL
/// package exposes it as a <c>WhereFullText</c>/<c>WhereFreeText</c> overload.
/// </summary>
internal interface IFullTextQuery<TEntity> where TEntity : class
{
    IFilterableQuery<TEntity> WithFullText(FullTextFilter filter);
}
