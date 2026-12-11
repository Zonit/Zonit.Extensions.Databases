using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using System.Reflection;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// SQL Server translations: full-text search with <c>CONTAINS</c> and <c>FREETEXT</c>.
/// </summary>
internal sealed class SqlServerProvider : DatabaseProvider
{
    public static SqlServerProvider Instance { get; } = new();

    private static readonly MethodInfo ContainsMethod = typeof(SqlServerDbFunctionsExtensions).GetMethod(
        nameof(SqlServerDbFunctionsExtensions.Contains),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    private static readonly MethodInfo FreeTextMethod = typeof(SqlServerDbFunctionsExtensions).GetMethod(
        nameof(SqlServerDbFunctionsExtensions.FreeText),
        [typeof(DbFunctions), typeof(string), typeof(string)])!;

    private SqlServerProvider()
    {
    }

    public override string Name => "SQL Server";

    /// <summary>
    /// <c>CONTAINS(column, @term)</c> or <c>FREETEXT(column, @term)</c>. The column needs a full-text index; the term
    /// is a parameter.
    /// </summary>
    /// <exception cref="NotSupportedException">The call names a text search configuration, which only PostgreSQL has.</exception>
    public override Expression<Func<TEntity, bool>> BuildFullTextPredicate<TEntity>(DbContext context, FullTextFilter filter)
    {
        if (filter.Configuration is not null)
        {
            throw new NotSupportedException(
                $"A text search configuration ('{filter.Configuration}') is a PostgreSQL setting. SQL Server searches with "
                + "the language of the column's full-text index; call WhereFullText/WhereFreeText without one.");
        }

        var method = filter.Mode == FullTextMode.Search ? ContainsMethod : FreeTextMethod;
        var call = Expression.Call(
            method,
            Expression.Property(null, typeof(EF), nameof(EF.Functions)),
            filter.Selector.Body,
            AsParameter(filter.Term));

        return Expression.Lambda<Func<TEntity, bool>>(call, filter.Selector.Parameters);
    }
}
