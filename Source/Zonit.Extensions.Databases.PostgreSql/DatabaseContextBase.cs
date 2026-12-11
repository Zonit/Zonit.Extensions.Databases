using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// Base DbContext: maps every Zonit.Extensions value object by convention, hides soft-deleted rows
/// (<see cref="DbContextBase.EnableSoftDeleteFilter"/>) and ignores extension properties
/// (<see cref="DbContextBase.AutoIgnoreExtensionProperties"/>).
/// </summary>
/// <remarks>
/// This class uses Entity Framework Core which requires dynamic code generation.
/// </remarks>
/// <param name="options">The options for this context.</param>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseContextBase(DbContextOptions options) : DbContextBase(options);

/// <summary>
/// <see cref="DatabaseContextBase"/> taking the context's own options, <see cref="DbContextOptions{TContext}"/>, as
/// <c>AddDbContextFactory</c> registers them.
/// </summary>
/// <typeparam name="TContext">The type of the context.</typeparam>
/// <param name="options">The options for this context.</param>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseContextBase<TContext>(DbContextOptions<TContext> options) : DatabaseContextBase(options)
    where TContext : DbContext;
