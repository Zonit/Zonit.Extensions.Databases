using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// PostgreSQL repository with a specific DbContext type: <see cref="ContextFactory"/> and
/// <see cref="CreateContextAsync"/> give the typed context to custom repository methods.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <typeparam name="TContext">The specific DbContext type.</typeparam>
/// <remarks>
/// <para>
/// Register the repository like any service (<c>services.AddScoped&lt;IBlogRepository, BlogRepository&gt;()</c>);
/// its constructor can take any other dependencies.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // Simple repository - no IServiceProvider needed!
/// internal class BlogRepository(IDbContextFactory&lt;DatabaseContext&gt; contextFactory)
///     : PostgreSqlRepository&lt;Blog, DatabaseContext&gt;(contextFactory), IBlogRepository;
/// 
/// // Repository with custom dependencies
/// internal class BlogRepository(
///     IDbContextFactory&lt;DatabaseContext&gt; contextFactory,
///     IMyCustomService myService)
///     : PostgreSqlRepository&lt;Blog, DatabaseContext&gt;(contextFactory), IBlogRepository
/// {
///     // Use myService here
/// }
/// </code>
/// </example>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public class PostgreSqlRepository<TEntity, TContext> : PostgreSqlRepository<TEntity>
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
    /// Creates a new PostgreSQL repository for a specific DbContext type.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory for the specific context type.</param>
    /// <remarks>
    /// This constructor does not provide extension support (e.g., User loading).
    /// Use the constructor with IServiceProvider for full extension support.
    /// </remarks>
    public PostgreSqlRepository(IDbContextFactory<TContext> contextFactory)
        : base(new DbContextFactoryAdapter<TContext>(contextFactory))
    {
        _typedContextFactory = contextFactory;
    }

    /// <summary>
    /// Creates a new PostgreSQL repository for a specific DbContext type with extension support.
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory for the specific context type.</param>
    /// <param name="serviceProvider">Service provider for resolving extensions.</param>
    /// <remarks>
    /// Use this constructor to enable extension support (e.g., User loading via IDatabaseExtension).
    /// </remarks>
    public PostgreSqlRepository(IDbContextFactory<TContext> contextFactory, IServiceProvider serviceProvider)
        : base(new DbContextFactoryAdapter<TContext>(contextFactory), serviceProvider)
    {
        _typedContextFactory = contextFactory;
    }

    /// <summary>
    /// Creates a new PostgreSQL repository using RepositoryContext for simplified dependency injection.
    /// </summary>
    /// <param name="context">Repository context containing all required dependencies.</param>
    /// <remarks>
    /// <para>
    /// <b>Recommended constructor</b> - simplifies DI and provides full extension support.
    /// </para>
    /// <para>
    /// Register <see cref="RepositoryContext{TContext}"/> by calling <c>services.AddDbPostgreSql&lt;TContext&gt;()</c>
    /// which automatically registers it as a scoped service.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// internal class BlogRepository(RepositoryContext&lt;DatabaseContext&gt; context)
    ///     : PostgreSqlRepository&lt;Blog, DatabaseContext&gt;(context), IBlogRepository;
    /// </code>
    /// </example>
    public PostgreSqlRepository(RepositoryContext<TContext> context)
        : base(new DbContextFactoryAdapter<TContext>(context.ContextFactory), context.ServiceProvider)
    {
        _typedContextFactory = context.ContextFactory;
    }
}
