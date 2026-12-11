using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// PostgreSQL repository with a specific DbContext type: <c>ContextFactory</c> and <c>CreateContextAsync</c> give the
/// typed context to custom repository methods.
/// </summary>
/// <typeparam name="TEntity">The entity type this repository manages.</typeparam>
/// <typeparam name="TContext">The specific DbContext type.</typeparam>
/// <remarks>
/// Register the repository like any service (<c>services.AddScoped&lt;IBlogRepository, BlogRepository&gt;()</c>);
/// its constructor can take any other dependencies.
/// </remarks>
/// <example>
/// <code>
/// internal class BlogRepository(RepositoryContext&lt;DatabaseContext&gt; context)
///     : PostgreSqlRepository&lt;Blog, DatabaseContext&gt;(context), IBlogRepository;
///
/// // With other dependencies
/// internal class BlogRepository(RepositoryContext&lt;DatabaseContext&gt; context, IMyService myService)
///     : PostgreSqlRepository&lt;Blog, DatabaseContext&gt;(context), IBlogRepository
/// {
/// }
/// </code>
/// </example>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public class PostgreSqlRepository<TEntity, TContext> : DatabaseRepository<TEntity, TContext>
    where TEntity : class
    where TContext : DbContext
{
    /// <summary>
    /// Creates the repository from the <see cref="RepositoryContext{TContext}"/> that <c>AddDbPostgreSql&lt;TContext&gt;</c>
    /// registers.
    /// </summary>
    /// <param name="context">The context factory and service provider.</param>
    public PostgreSqlRepository(RepositoryContext<TContext> context)
        : base(context.ContextFactory, context.ServiceProvider, PostgreSqlProvider.Instance)
    {
    }

    /// <summary>
    /// Creates the repository from a context factory and the service provider that resolves the mapping service and
    /// the extension providers, for a repository built by hand (a test).
    /// </summary>
    /// <param name="contextFactory">The EF Core DbContext factory for the specific context type.</param>
    /// <param name="serviceProvider">Service provider for mapping and extension resolution.</param>
    public PostgreSqlRepository(IDbContextFactory<TContext> contextFactory, IServiceProvider serviceProvider)
        : base(contextFactory, serviceProvider, PostgreSqlProvider.Instance)
    {
    }
}
