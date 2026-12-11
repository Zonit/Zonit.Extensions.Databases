using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// SQL Server repository: CRUD operations and the fluent query API (<see cref="IDatabaseRepository{TEntity}"/>) over an
/// EF Core context factory. Full-text search translates to <c>CONTAINS</c>/<c>FREETEXT</c>.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <remarks>
/// <para>
/// Derive from <see cref="SqlServerRepository{TEntity, TContext}"/> to get the typed context in custom methods.
/// </para>
/// <para>
/// This class uses Entity Framework Core which requires dynamic code generation. Native AOT compilation may not work
/// correctly with all features.
/// </para>
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public class SqlServerRepository<TEntity> : DatabaseRepository<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Creates a new SQL Server repository.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory.</param>
    /// <param name="serviceProvider">Optional service provider for extension and mapping resolution.</param>
    public SqlServerRepository(IDbContextFactory<DbContext> contextFactory, IServiceProvider? serviceProvider = null)
        : base(contextFactory, serviceProvider, SqlServerProvider.Instance)
    {
    }
}
