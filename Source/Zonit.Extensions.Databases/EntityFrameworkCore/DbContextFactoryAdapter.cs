using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// Adapter to convert typed IDbContextFactory to non-generic one.
/// </summary>
/// <remarks>
/// Uses Entity Framework Core which requires dynamic code generation.
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
internal sealed class DbContextFactoryAdapter<TContext>(IDbContextFactory<TContext> innerFactory) : IDbContextFactory<DbContext>
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _innerFactory = innerFactory;

    public DbContext CreateDbContext() => _innerFactory.CreateDbContext();

    // Forwarded, so a factory with real asynchronous creation (a pooled one) keeps it.
    public async Task<DbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        => await _innerFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
}
