using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using System.Reflection;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// What a provider package adds to the shared repository and query builder: the translation of the parts EF Core
/// leaves to each database. One instance per provider, passed to <see cref="DatabaseRepository{TEntity}"/>.
/// </summary>
internal abstract class DatabaseProvider
{
    private static readonly FieldInfo TermValue = typeof(Term).GetField(nameof(Term.Value))!;

    /// <summary>
    /// The database, for messages: <c>SQL Server</c>, <c>PostgreSQL</c>.
    /// </summary>
    public abstract string Name { get; }

    /// <summary>
    /// Builds <c>x =&gt; condition</c> for a <c>WhereFullText</c>/<c>WhereFreeText</c> call, over the parameter of
    /// <see cref="FullTextFilter.Selector"/>.
    /// </summary>
    /// <param name="context">The context the query runs on (provider options, model).</param>
    /// <param name="filter">The condition.</param>
    public abstract Expression<Func<TEntity, bool>> BuildFullTextPredicate<TEntity>(DbContext context, FullTextFilter filter)
        where TEntity : class;

    /// <summary>
    /// <paramref name="value"/> as EF Core sends a captured variable: a parameter, so every search term shares one
    /// cached query and one execution plan. A constant would be written into the SQL, compiling a new query per term.
    /// </summary>
    protected static Expression AsParameter(string value)
        => Expression.Field(Expression.Constant(new Term(value)), TermValue);

    private sealed class Term(string value)
    {
        public readonly string Value = value;
    }
}
