using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using NpgsqlTypes;
using System.Linq.Expressions;
using System.Reflection;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// PostgreSQL translations: full-text search with <c>to_tsvector</c> and <c>websearch_to_tsquery</c>/<c>plainto_tsquery</c>.
/// </summary>
internal sealed class PostgreSqlProvider : DatabaseProvider
{
    public static PostgreSqlProvider Instance { get; } = new();

    private static readonly MethodInfo ToTsVectorMethod = typeof(NpgsqlFullTextSearchDbFunctionsExtensions).GetMethod(
        nameof(NpgsqlFullTextSearchDbFunctionsExtensions.ToTsVector),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    private static readonly MethodInfo WebSearchToTsQueryMethod = typeof(NpgsqlFullTextSearchDbFunctionsExtensions).GetMethod(
        nameof(NpgsqlFullTextSearchDbFunctionsExtensions.WebSearchToTsQuery),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    private static readonly MethodInfo PlainToTsQueryMethod = typeof(NpgsqlFullTextSearchDbFunctionsExtensions).GetMethod(
        nameof(NpgsqlFullTextSearchDbFunctionsExtensions.PlainToTsQuery),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    private static readonly MethodInfo MatchesMethod = typeof(NpgsqlFullTextSearchLinqExtensions).GetMethod(
        nameof(NpgsqlFullTextSearchLinqExtensions.Matches),
        [typeof(NpgsqlTsVector), typeof(NpgsqlTsQuery)])!;

    private PostgreSqlProvider()
    {
    }

    public override string Name => "PostgreSQL";

    /// <summary>
    /// <c>to_tsvector('config', column) @@ websearch_to_tsquery('config', @term)</c> (<c>WhereFullText</c>) or
    /// <c>... @@ plainto_tsquery('config', @term)</c> (<c>WhereFreeText</c>).
    /// </summary>
    /// <remarks>
    /// The configuration is written into the SQL as a literal, not sent as a parameter, so the condition matches an
    /// expression index on <c>to_tsvector('config', column)</c>: PostgreSQL uses such an index only for the same
    /// expression. The term is a parameter.
    /// </remarks>
    public override Expression<Func<TEntity, bool>> BuildFullTextPredicate<TEntity>(DbContext context, FullTextFilter filter)
    {
        var configuration = Expression.Constant(filter.Configuration ?? ConfigurationOf(context));
        var functions = Expression.Property(null, typeof(EF), nameof(EF.Functions));

        var vector = Expression.Call(ToTsVectorMethod, functions, configuration, filter.Selector.Body);
        var query = Expression.Call(
            filter.Mode == FullTextMode.Search ? WebSearchToTsQueryMethod : PlainToTsQueryMethod,
            functions,
            configuration,
            AsParameter(filter.Term));

        return Expression.Lambda<Func<TEntity, bool>>(
            Expression.Call(MatchesMethod, vector, query),
            filter.Selector.Parameters);
    }

    /// <summary>
    /// The context's text search configuration (<see cref="PostgreSqlDatabaseOptions.FullTextConfiguration"/>, or
    /// <c>UseZonitFullTextConfiguration</c>), else <see cref="PostgreSqlDatabaseOptions.DefaultFullTextConfiguration"/>.
    /// </summary>
    private static string ConfigurationOf(DbContext context)
        => context.GetService<IDbContextOptions>().FindExtension<FullTextOptionsExtension>()?.Configuration
           ?? PostgreSqlDatabaseOptions.DefaultFullTextConfiguration;
}
