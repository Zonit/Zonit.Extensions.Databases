using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// What a repository is built from: the context factory and the service provider. Applications take the provider's
/// <c>RepositoryContext&lt;TContext&gt;</c>, which <c>AddDbSqlServer</c>/<c>AddDbPostgreSql</c> register, not this class.
/// </summary>
/// <typeparam name="TContext">The type of the database context.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class DatabaseRepositoryContext<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>
    where TContext : DbContext
{
    /// <summary>
    /// Creates the context. Only the provider packages derive from this class.
    /// </summary>
    internal DatabaseRepositoryContext(IDbContextFactory<TContext> contextFactory, IServiceProvider serviceProvider)
    {
        ContextFactory = contextFactory;
        ServiceProvider = serviceProvider;
    }

    /// <summary>
    /// Gets the factory for creating database context instances.
    /// </summary>
    public IDbContextFactory<TContext> ContextFactory { get; }

    /// <summary>
    /// Gets the service provider for resolving dependencies.
    /// </summary>
    public IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// Creates a new database context instance asynchronously.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A new database context instance.</returns>
    public Task<TContext> CreateContextAsync(CancellationToken cancellationToken = default)
        => ContextFactory.CreateDbContextAsync(cancellationToken);

    /// <summary>
    /// Creates a new database context instance synchronously. Internal: applications use
    /// <see cref="CreateContextAsync"/>, which does not block a thread on opening the connection.
    /// </summary>
    /// <returns>A new database context instance.</returns>
    internal TContext CreateContext()
        => ContextFactory.CreateDbContext();
}
