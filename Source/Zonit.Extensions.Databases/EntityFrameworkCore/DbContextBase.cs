using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// What every provider's <c>DatabaseContextBase</c> configures: the Zonit.Extensions value objects by convention, the
/// soft-delete query filter, and ignored extension properties. Derive from the provider's <c>DatabaseContextBase</c>
/// (<c>Zonit.Extensions.Databases.SqlServer</c> or <c>.PostgreSql</c>), not from this class.
/// </summary>
/// <remarks>
/// This class uses Entity Framework Core which requires dynamic code generation.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
public abstract class DbContextBase : DbContext
{
    /// <summary>
    /// Creates the context. Only the provider packages derive from this class.
    /// </summary>
    /// <param name="options">The options for this context.</param>
    internal DbContextBase(DbContextOptions options) : base(options)
    {
    }

    /// <summary>
    /// Gets whether extension properties should be automatically ignored (no [NotMapped] needed).
    /// Default is true. Override and return false to disable automatic ignoring.
    /// <c>modelBuilder.IgnoreExtensionProperties()</c> describes which properties count: a navigation to a type the
    /// application maps (a <c>DbSet</c>, explicit configuration before <c>base.OnModelCreating</c>, or an owned type) is
    /// kept.
    /// </summary>
    protected virtual bool AutoIgnoreExtensionProperties => true;

    /// <summary>
    /// Gets whether the <see cref="SoftDeleteQueryFilter.Name"/> query filter hides soft-deleted
    /// <see cref="ISoftDeletable"/> rows. Default is true. Override and return false to see them in every query, as
    /// before 11.0.0.
    /// </summary>
    /// <remarks>
    /// Bypass it per query with <c>WithDeleted()</c>/<c>OnlyDeleted()</c>, or with
    /// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c> in your own EF Core queries.
    /// <c>configurationBuilder.UseZonitSoftDeleteFilter()</c> lists the entity types that are skipped.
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
        ModelConventions.UseValueObjectConventions(configurationBuilder);

        if (EnableSoftDeleteFilter)
            ModelConventions.UseSoftDeleteFilter(configurationBuilder);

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
        // Extension properties (User, Organization, ...) need no [NotMapped].
        if (AutoIgnoreExtensionProperties)
            ModelConventions.IgnoreExtensionProperties(modelBuilder);

        base.OnModelCreating(modelBuilder);
    }
}
