using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// The repository with a specific context type, which every provider shares: <see cref="ContextFactory"/> and
/// <see cref="CreateContextAsync"/> give the typed context to custom repository methods. Derive from a provider's
/// repository, <c>SqlServerRepository&lt;TEntity, TContext&gt;</c> or <c>PostgreSqlRepository&lt;TEntity, TContext&gt;</c>,
/// not from this class.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <typeparam name="TContext">The specific DbContext type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseRepository<TEntity, TContext> : DatabaseRepository<TEntity>
    where TEntity : class
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _typedContextFactory;

    /// <summary>
    /// Gets the typed DbContext factory for creating database contexts.
    /// Use this when you need direct access to the specific DbContext type.
    /// </summary>
    protected new IDbContextFactory<TContext> ContextFactory => _typedContextFactory;

    /// <summary>
    /// Creates a new database context asynchronously.
    /// This is a convenience method for derived repositories that need direct database access.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A new TContext instance. Remember to dispose it (use await using).</returns>
    protected new ValueTask<TContext> CreateContextAsync(CancellationToken cancellationToken = default)
        => new(_typedContextFactory.CreateDbContextAsync(cancellationToken));

    /// <summary>
    /// Creates the repository. Only the provider packages derive from this class.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory for the specific context type.</param>
    /// <param name="serviceProvider">Service provider for extension and mapping resolution.</param>
    /// <param name="provider">The provider's translations.</param>
    internal DatabaseRepository(
        IDbContextFactory<TContext> contextFactory,
        IServiceProvider? serviceProvider,
        DatabaseProvider provider)
        : base(
            new DbContextFactoryAdapter<TContext>(contextFactory ?? throw new ArgumentNullException(nameof(contextFactory))),
            serviceProvider,
            provider)
    {
        _typedContextFactory = contextFactory;
    }
}
