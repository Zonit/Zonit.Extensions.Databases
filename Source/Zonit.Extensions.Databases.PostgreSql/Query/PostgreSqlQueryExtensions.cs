using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using System.Linq.Expressions;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// PostgreSQL full-text search with a text search configuration chosen per call or per context.
/// </summary>
public static class PostgreSqlQueryExtensions
{
    /// <summary>
    /// Filters by a full-text search with <paramref name="configuration"/> instead of the context's
    /// (<see cref="PostgreSqlDatabaseOptions.FullTextConfiguration"/>):
    /// <c>to_tsvector('configuration', column) @@ websearch_to_tsquery('configuration', @term)</c>. The term accepts web
    /// search syntax: words, <c>"quoted phrases"</c>, <c>or</c>, <c>-excluded</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="query">The query.</param>
    /// <param name="propertySelector">The text column.</param>
    /// <param name="searchTerm">What to search for.</param>
    /// <param name="configuration">The text search configuration, for example <c>english</c>.</param>
    /// <returns>The query with the condition.</returns>
    /// <exception cref="NotSupportedException">The query is not a Zonit.Extensions.Databases query.</exception>
    public static IFilterableQuery<TEntity> WhereFullText<TEntity>(
        this IFilterableQuery<TEntity> query,
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm,
        string configuration) where TEntity : class
        => WithFullText(query, propertySelector, searchTerm, configuration, FullTextMode.Search);

    /// <summary>
    /// Filters by a full-text search of plain words with <paramref name="configuration"/> instead of the context's:
    /// <c>to_tsvector('configuration', column) @@ plainto_tsquery('configuration', @term)</c>, every word of the term
    /// required.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="query">The query.</param>
    /// <param name="propertySelector">The text column.</param>
    /// <param name="searchTerm">What to search for.</param>
    /// <param name="configuration">The text search configuration, for example <c>english</c>.</param>
    /// <returns>The query with the condition.</returns>
    /// <exception cref="NotSupportedException">The query is not a Zonit.Extensions.Databases query.</exception>
    public static IFilterableQuery<TEntity> WhereFreeText<TEntity>(
        this IFilterableQuery<TEntity> query,
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm,
        string configuration) where TEntity : class
        => WithFullText(query, propertySelector, searchTerm, configuration, FullTextMode.FreeText);

    /// <summary>
    /// Sets the text search configuration of <c>WhereFullText</c>/<c>WhereFreeText</c> for a context whose options you
    /// build yourself. <c>AddDbContextPostgreSql</c> sets it from
    /// <see cref="PostgreSqlDatabaseOptions.FullTextConfiguration"/>.
    /// </summary>
    /// <param name="optionsBuilder">The context's options.</param>
    /// <param name="configuration">The text search configuration, for example <c>english</c>.</param>
    /// <returns>The options builder for chaining.</returns>
    public static DbContextOptionsBuilder UseZonitFullTextConfiguration(
        this DbContextOptionsBuilder optionsBuilder,
        string configuration)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new FullTextOptionsExtension(configuration));
        return optionsBuilder;
    }

    private static IFilterableQuery<TEntity> WithFullText<TEntity>(
        IFilterableQuery<TEntity> query,
        Expression<Func<TEntity, string>> propertySelector,
        string searchTerm,
        string configuration,
        FullTextMode mode) where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(propertySelector);
        ArgumentException.ThrowIfNullOrWhiteSpace(searchTerm);
        ArgumentException.ThrowIfNullOrWhiteSpace(configuration);

        if (query is not IFullTextQuery<TEntity> fullText)
        {
            throw new NotSupportedException(
                $"{query.GetType().Name} is not a Zonit.Extensions.Databases query; a text search configuration per call "
                + "needs one (repository.AsQuery(), Where(...), ...).");
        }

        return fullText.WithFullText(new FullTextFilter(propertySelector, searchTerm, mode, configuration));
    }
}
