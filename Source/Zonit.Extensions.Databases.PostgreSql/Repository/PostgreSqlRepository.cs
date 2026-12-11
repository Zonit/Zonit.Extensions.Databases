using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// PostgreSQL repository: CRUD operations and the fluent query API (<see cref="IDatabaseRepository{TEntity}"/>) over an
/// EF Core context factory. Full-text search translates to <c>to_tsvector</c> with <c>websearch_to_tsquery</c> or
/// <c>plainto_tsquery</c>.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <remarks>
/// <para>
/// Derive from <see cref="PostgreSqlRepository{TEntity, TContext}"/> to get the typed context in custom methods.
/// </para>
/// <para>
/// This class uses Entity Framework Core which requires dynamic code generation. Native AOT compilation may not work
/// correctly with all features.
/// </para>
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public class PostgreSqlRepository<TEntity> : DatabaseRepository<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Creates a new PostgreSQL repository.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory.</param>
    /// <param name="serviceProvider">Optional service provider for extension and mapping resolution.</param>
    public PostgreSqlRepository(IDbContextFactory<DbContext> contextFactory, IServiceProvider? serviceProvider = null)
        : base(contextFactory, serviceProvider, PostgreSqlProvider.Instance)
    {
    }
}
