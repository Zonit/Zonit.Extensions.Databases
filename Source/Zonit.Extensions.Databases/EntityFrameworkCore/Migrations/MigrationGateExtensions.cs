using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.Migrations;

namespace Zonit.Extensions;

/// <summary>
/// Wires the <see cref="MigrationMode.Gated"/> wait into context options built outside <c>AddDbContextSqlServer</c> and
/// <c>AddDbContextPostgreSql</c>.
/// </summary>
public static class MigrationGateExtensions
{
    /// <summary>
    /// Makes every database use of <typeparamref name="TContext"/> wait until its startup migration has been applied,
    /// when the migration mode resolves to <see cref="MigrationMode.Gated"/>. Call it in your own
    /// <c>AddDbContextFactory</c> / <c>AddDbContext</c> options action for a context registered with
    /// <c>AddDbMigration</c>. <c>AddDbSqlServer</c>, <c>AddDbPostgreSql</c> and their <c>AddDbContext*</c> already do this.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type the options are for.</typeparam>
    /// <param name="optionsBuilder">The options being built.</param>
    /// <param name="serviceProvider">The application service provider (the one passed to the options action).</param>
    /// <returns>The options builder for chaining.</returns>
    /// <remarks>
    /// It adds a connection interceptor. Once the migration has been applied, the interceptor costs one completed-check
    /// per connection open. In the other modes, or when the context has no startup migration, it never waits.
    /// </remarks>
    public static DbContextOptionsBuilder AddMigrationGate<TContext>(
        this DbContextOptionsBuilder optionsBuilder,
        IServiceProvider serviceProvider) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        // Registered by AddDbContext{Provider} and AddDbMigration; without them there is nothing to wait for.
        var interceptor = serviceProvider.GetService<MigrationGateInterceptor<TContext>>();
        if (interceptor is not null)
            optionsBuilder.AddInterceptors(interceptor);

        return optionsBuilder;
    }
}
