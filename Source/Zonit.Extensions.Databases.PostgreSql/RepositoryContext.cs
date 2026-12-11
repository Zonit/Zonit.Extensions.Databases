using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// What a repository is built from: the context factory and the service provider. <c>AddDbPostgreSql&lt;TContext&gt;</c>
/// registers it scoped; a repository takes it in its constructor and passes it on.
/// </summary>
/// <typeparam name="TContext">The type of the database context.</typeparam>
/// <param name="contextFactory">The factory for creating database context instances.</param>
/// <param name="serviceProvider">The service provider for resolving dependencies.</param>
public sealed class RepositoryContext<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(
    IDbContextFactory<TContext> contextFactory,
    IServiceProvider serviceProvider)
    : DatabaseRepositoryContext<TContext>(contextFactory, serviceProvider)
    where TContext : DbContext;
