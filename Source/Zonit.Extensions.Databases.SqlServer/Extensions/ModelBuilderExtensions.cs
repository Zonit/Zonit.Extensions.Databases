using Microsoft.EntityFrameworkCore;
using System.ComponentModel;

namespace Zonit.Extensions.Databases.SqlServer.Extensions;

/// <summary>
/// Removed in 11.0. The model configuration methods (<c>SetPrefix</c>, <c>IgnoreExtensionProperties</c>,
/// <c>UseZonitValueObjectConventions</c>, <c>UseZonitSoftDeleteFilter</c>) are
/// <see cref="ZonitModelBuilderExtensions"/> in <c>Microsoft.EntityFrameworkCore</c>, the same for every provider; this
/// class keeps the compile error for <c>UseZonitValueObjects</c>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ModelBuilderExtensions
{
    /// <summary>
    /// Removed in 11.0: use <see cref="ZonitModelBuilderExtensions.UseZonitValueObjectConventions"/> in <c>ConfigureConventions</c>.
    /// </summary>
    /// <remarks>
    /// The property loop duplicated the conventions, overwrote explicit configuration made before it, and only saw
    /// properties already in the model. <c>DatabaseContextBase</c> applies the conventions; a plain
    /// <c>DbContext</c> calls <c>configurationBuilder.UseZonitValueObjectConventions()</c> in <c>ConfigureConventions</c>,
    /// and explicit configuration in <c>OnModelCreating</c> wins over them.
    /// </remarks>
    [Obsolete("UseZonitValueObjects is removed. Call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions instead (DatabaseContextBase already does); explicit configuration in OnModelCreating wins over the conventions.", error: true)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ModelBuilder UseZonitValueObjects(this ModelBuilder modelBuilder)
        => throw new NotSupportedException(
            "UseZonitValueObjects is removed in 11.0: call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions.");
}
