using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.SqlServer;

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
}
