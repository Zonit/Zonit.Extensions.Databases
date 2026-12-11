using Microsoft.EntityFrameworkCore;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.SqlServer.Extensions;

/// <summary>
/// Model configuration for SQL Server: value-object conventions, the soft-delete filter, extension properties and table
/// prefixes. <see cref="DatabaseContextBase{TContext}"/> applies the first three; call them yourself on a plain
/// <c>DbContext</c>.
/// </summary>
public static class ModelBuilderExtensions
{
    /// <summary>
    /// Ignores extension properties, so they need no <c>[NotMapped]</c> attribute. An extension property is a
    /// class-typed property <c>X</c> next to an <c>XId</c> property (for example <c>UserModel? User</c> and
    /// <c>Guid? UserId</c>) whose type the application does not map itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>X</c> + <c>XId</c> is also EF Core's own pattern for a reference navigation and its foreign key
    /// (<c>Post.Blog</c> + <c>Post.BlogId</c>), so a property is not ignored when its type is mapped by the application:
    /// </para>
    /// <list type="bullet">
    /// <item>an entity type with a <c>DbSet</c> property on the context;</item>
    /// <item>an entity type configured with <c>modelBuilder.Entity&lt;T&gt;()</c> or an
    /// <c>IEntityTypeConfiguration&lt;T&gt;</c> before this method runs;</item>
    /// <item>an owned type (<c>[Owned]</c>, <c>modelBuilder.Owned&lt;T&gt;()</c>, or <c>OwnsOne</c>/<c>OwnsMany</c>
    /// configured before this method runs).</item>
    /// </list>
    /// <para>
    /// A type EF Core only found through the property itself is treated as an extension model and the property is
    /// ignored, as before. <see cref="DatabaseContextBase"/> calls this method at the start of its
    /// <c>OnModelCreating</c>, so configuration written before <c>base.OnModelCreating(modelBuilder)</c> is seen.
    /// To keep a navigation the rules above do not cover, configure it explicitly (<c>HasOne</c>) after the base call;
    /// to ignore a property they keep, use <c>[NotMapped]</c> or <c>Ignore</c>.
    /// </para>
    /// <para>
    /// Up to 1.1.4 every such property was ignored, real navigations included: no foreign key was created and the
    /// navigation could not be loaded.
    /// </para>
    /// </remarks>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// // Before: Required [NotMapped] attribute
    /// public class Blog
    /// {
    ///     [NotMapped]
    ///     public UserModel? User { get; set; }
    ///     public Guid? UserId { get; set; }
    /// }
    /// 
    /// // After: No attribute needed, just call IgnoreExtensionProperties()
    /// protected override void OnModelCreating(ModelBuilder modelBuilder)
    /// {
    ///     modelBuilder.IgnoreExtensionProperties();
    ///     base.OnModelCreating(modelBuilder);
    /// }
    /// </code>
    /// </example>
    public static ModelBuilder IgnoreExtensionProperties(this ModelBuilder modelBuilder)
        => ModelConventions.IgnoreExtensionProperties(modelBuilder);

    /// <summary>
    /// Configures table naming convention for all entities.
    /// Generates table names in format: [schema].[prefix.EntityName]
    /// </summary>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <param name="schema">The database schema (e.g., "Zonit", "dbo").</param>
    /// <param name="prefix">Optional prefix for table names (e.g., "Examples", "Blog").</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// protected override void OnModelCreating(ModelBuilder modelBuilder)
    /// {
    ///     // Tables will be: [Zonit].[Examples.Blog], [Zonit].[Examples.User]
    ///     modelBuilder.SetPrefix("Zonit", "Examples");
    ///     
    ///     // Or without prefix: [Zonit].[Blog], [Zonit].[User]
    ///     modelBuilder.SetPrefix("Zonit");
    ///     
    ///     base.OnModelCreating(modelBuilder);
    /// }
    /// </code>
    /// </example>
    public static ModelBuilder SetPrefix(this ModelBuilder modelBuilder, string schema, string? prefix = null)
        => ModelConventions.SetPrefix(modelBuilder, schema, prefix);

    /// <summary>
    /// Configures table naming convention with a custom naming function.
    /// </summary>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <param name="tableNameFactory">Function that generates table name from entity type.</param>
    /// <param name="schema">The database schema.</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// modelBuilder.SetPrefix(
    ///     entityType => $"App_{entityType.Name}",
    ///     schema: "dbo");
    /// </code>
    /// </example>
    public static ModelBuilder SetPrefix(this ModelBuilder modelBuilder, Func<Type, string> tableNameFactory, string schema)
        => ModelConventions.SetPrefix(modelBuilder, tableNameFactory, schema);

    /// <summary>
    /// Adds the <see cref="SoftDeleteQueryFilter.Name"/> query filter (<c>DeletedAt == null</c>) to every
    /// <see cref="ISoftDeletable"/> entity type, so soft-deleted rows are hidden from queries (including
    /// <c>Find</c>, includes and the repository's reads) until a query bypasses it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="DatabaseContextBase"/> already calls this (see its <c>EnableSoftDeleteFilter</c>); call it from
    /// <c>ConfigureConventions</c> of a context that does not derive from it.
    /// </para>
    /// <para>
    /// A filter the context configures under the same name (<c>HasQueryFilter(SoftDeleteQueryFilter.Name, ...)</c>) is
    /// kept instead, which is also how to change or disable (<c>e =&gt; true</c>) it for one entity type. Skipped: types
    /// with an unnamed filter (EF Core cannot combine it with named ones; add <c>DeletedAt == null</c> to it), derived
    /// types (the root of the hierarchy must implement <see cref="ISoftDeletable"/>), owned types, and types without a
    /// mapped <c>DeletedAt</c>.
    /// </para>
    /// </remarks>
    /// <param name="configurationBuilder">The ModelConfigurationBuilder instance.</param>
    /// <returns>The ModelConfigurationBuilder instance for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static ModelConfigurationBuilder UseZonitSoftDeleteFilter(this ModelConfigurationBuilder configurationBuilder)
        => ModelConventions.UseSoftDeleteFilter(configurationBuilder);

    /// <summary>
    /// Configures conventions for Zonit Value Objects using EF Core 7+ ConfigureConventions.
    /// Use this in your DbContext's ConfigureConventions method for automatic configuration.
    /// </summary>
    /// <remarks>
    /// Configuration of a property in <c>OnModelCreating</c> wins over these conventions. This also maps
    /// <c>Percent</c> and <c>Percent?</c> (<c>decimal(18,4)</c>), <c>Slug</c> (<c>varchar(120)</c>) and
    /// <c>UserAgent</c> (<c>varchar(512)</c>).
    /// </remarks>
    /// <param name="configurationBuilder">The ModelConfigurationBuilder instance.</param>
    /// <returns>The ModelConfigurationBuilder instance for chaining.</returns>
    public static ModelConfigurationBuilder UseZonitValueObjectConventions(this ModelConfigurationBuilder configurationBuilder)
        => ModelConventions.UseValueObjectConventions(configurationBuilder);

    /// <summary>
    /// Removed in 11.0: use <see cref="UseZonitValueObjectConventions"/> in <c>ConfigureConventions</c>.
    /// </summary>
    /// <remarks>
    /// The property loop duplicated the conventions, overwrote explicit configuration made before it, and only saw
    /// properties already in the model. <see cref="DatabaseContextBase"/> applies the conventions; a plain
    /// <c>DbContext</c> calls <c>configurationBuilder.UseZonitValueObjectConventions()</c> in <c>ConfigureConventions</c>,
    /// and explicit configuration in <c>OnModelCreating</c> wins over them.
    /// </remarks>
    [Obsolete("UseZonitValueObjects is removed. Call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions instead (DatabaseContextBase already does); explicit configuration in OnModelCreating wins over the conventions.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ModelBuilder UseZonitValueObjects(this ModelBuilder modelBuilder)
        => throw new NotSupportedException(
            "UseZonitValueObjects is removed in 11.0: call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions.");
}
