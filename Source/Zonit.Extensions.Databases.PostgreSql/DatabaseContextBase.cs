using Microsoft.EntityFrameworkCore;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.PostgreSql.Extensions;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// Base DbContext with automatic configuration for Zonit Value Objects.
/// Inherit from this class to automatically enable Culture, UrlSlug, Title, Description, Price, and Money value objects.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DatabaseContextBase"/> class.
/// This class uses Entity Framework Core which requires dynamic code generation.
/// </remarks>
/// <param name="options">The options for this context.</param>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseContextBase(DbContextOptions options) : DbContext(options)
{
    /// <summary>
    /// Gets whether extension properties should be automatically ignored (no [NotMapped] needed).
    /// Default is true. Override and return false to disable automatic ignoring.
    /// <see cref="ModelBuilderExtensions.IgnoreExtensionProperties"/> describes which properties count: a navigation to
    /// a type the application maps (a <c>DbSet</c>, explicit configuration before <c>base.OnModelCreating</c>, or an
    /// owned type) is kept.
    /// </summary>
    protected virtual bool AutoIgnoreExtensionProperties => true;

    /// <summary>
    /// Gets whether the <see cref="SoftDeleteQueryFilter.Name"/> query filter hides soft-deleted
    /// <see cref="ISoftDeletable"/> rows. Default is true. Override and return false to see them in every query, as
    /// before 11.0.0.
    /// </summary>
    /// <remarks>
    /// Bypass it per query with <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, or with
    /// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c> in your own EF Core queries. See
    /// <see cref="ModelBuilderExtensions.UseZonitSoftDeleteFilter"/> for the entity types that are skipped.
    /// </remarks>
    protected virtual bool EnableSoftDeleteFilter => true;

    /// <summary>
    /// Configures conventions for Zonit Value Objects: every property of a value object type (<c>Title</c>, <c>Price</c>,
    /// <c>Culture</c>, ...) gets its value converter and column facets (max length, precision) by convention.
    /// Also adds the soft-delete query filter (see <see cref="EnableSoftDeleteFilter"/>).
    /// Override this method to add additional conventions, but always call base.ConfigureConventions(configurationBuilder).
    /// </summary>
    /// <remarks>
    /// Convention-level configuration: an explicit per-property setting in <c>OnModelCreating</c>
    /// (for example <c>Property(x => x.Title).HasMaxLength(100)</c>) takes precedence.
    /// </remarks>
    /// <param name="configurationBuilder">The builder being used to configure conventions.</param>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Automatically configure Zonit Value Objects conventions
        configurationBuilder.UseZonitValueObjectConventions();

        if (EnableSoftDeleteFilter)
            configurationBuilder.UseZonitSoftDeleteFilter();

        base.ConfigureConventions(configurationBuilder);
    }

    /// <summary>
    /// Ignores extension properties (see <see cref="AutoIgnoreExtensionProperties"/>).
    /// Override this method to add additional configuration, but always call base.OnModelCreating(modelBuilder).
    /// </summary>
    /// <remarks>
    /// Value object converters are configured by convention in <see cref="ConfigureConventions"/>, not here, so the
    /// position of the <c>base.OnModelCreating</c> call does not affect them.
    /// </remarks>
    /// <param name="modelBuilder">The builder being used to construct the model for this context.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Automatically ignore extension properties (User, Organization, etc.)
        // No [NotMapped] attributes needed on extension properties
        if (AutoIgnoreExtensionProperties)
            modelBuilder.IgnoreExtensionProperties();

        base.OnModelCreating(modelBuilder);
    }
}

/// <summary>
/// Generic base DbContext with automatic configuration for Zonit Value Objects.
/// Inherit from this class to automatically enable Culture, UrlSlug, Title, Description, Price, and Money value objects.
/// </summary>
/// <typeparam name="TContext">The type of the context.</typeparam>
/// <remarks>
/// This class uses Entity Framework Core which requires dynamic code generation.
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DatabaseContextBase<TContext> : DbContext where TContext : DbContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseContextBase{TContext}"/> class.
    /// </summary>
    /// <param name="options">The options for this context.</param>
    protected DatabaseContextBase(DbContextOptions<TContext> options) : base(options)
    {
    }

    /// <summary>
    /// Gets whether extension properties should be automatically ignored (no [NotMapped] needed).
    /// Default is true. Override and return false to disable automatic ignoring.
    /// <see cref="ModelBuilderExtensions.IgnoreExtensionProperties"/> describes which properties count: a navigation to
    /// a type the application maps (a <c>DbSet</c>, explicit configuration before <c>base.OnModelCreating</c>, or an
    /// owned type) is kept.
    /// </summary>
    protected virtual bool AutoIgnoreExtensionProperties => true;

    /// <summary>
    /// Gets whether the <see cref="SoftDeleteQueryFilter.Name"/> query filter hides soft-deleted
    /// <see cref="ISoftDeletable"/> rows. Default is true. Override and return false to see them in every query, as
    /// before 11.0.0.
    /// </summary>
    /// <remarks>
    /// Bypass it per query with <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, or with
    /// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c> in your own EF Core queries. See
    /// <see cref="ModelBuilderExtensions.UseZonitSoftDeleteFilter"/> for the entity types that are skipped.
    /// </remarks>
    protected virtual bool EnableSoftDeleteFilter => true;

    /// <summary>
    /// Configures conventions for Zonit Value Objects: every property of a value object type (<c>Title</c>, <c>Price</c>,
    /// <c>Culture</c>, ...) gets its value converter and column facets (max length, precision) by convention.
    /// Also adds the soft-delete query filter (see <see cref="EnableSoftDeleteFilter"/>).
    /// Override this method to add additional conventions, but always call base.ConfigureConventions(configurationBuilder).
    /// </summary>
    /// <remarks>
    /// Convention-level configuration: an explicit per-property setting in <c>OnModelCreating</c>
    /// (for example <c>Property(x => x.Title).HasMaxLength(100)</c>) takes precedence.
    /// </remarks>
    /// <param name="configurationBuilder">The builder being used to configure conventions.</param>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Automatically configure Zonit Value Objects conventions
        configurationBuilder.UseZonitValueObjectConventions();

        if (EnableSoftDeleteFilter)
            configurationBuilder.UseZonitSoftDeleteFilter();

        base.ConfigureConventions(configurationBuilder);
    }

    /// <summary>
    /// Ignores extension properties (see <see cref="AutoIgnoreExtensionProperties"/>).
    /// Override this method to add additional configuration, but always call base.OnModelCreating(modelBuilder).
    /// </summary>
    /// <remarks>
    /// Value object converters are configured by convention in <see cref="ConfigureConventions"/>, not here, so the
    /// position of the <c>base.OnModelCreating</c> call does not affect them.
    /// </remarks>
    /// <param name="modelBuilder">The builder being used to construct the model for this context.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Automatically ignore extension properties (User, Organization, etc.)
        // No [NotMapped] attributes needed on extension properties
        if (AutoIgnoreExtensionProperties)
            modelBuilder.IgnoreExtensionProperties();

        base.OnModelCreating(modelBuilder);
    }
}
