namespace Zonit.Extensions.Databases;

/// <summary>
/// The named EF Core query filter that hides soft-deleted <see cref="ISoftDeletable"/> rows.
/// </summary>
/// <remarks>
/// Added to every <see cref="ISoftDeletable"/> entity by the provider packages' <c>DatabaseContextBase</c> (SQL Server and
/// PostgreSQL), or by <c>UseZonitSoftDeleteFilter()</c> on a plain context. In your own EF Core queries, bypass it with
/// <c>IgnoreQueryFilters([SoftDeleteQueryFilter.Name])</c>: unlike <c>IgnoreQueryFilters()</c>, that keeps your
/// other named filters (for example a tenant filter).
/// </remarks>
public static class SoftDeleteQueryFilter
{
    /// <summary>
    /// The filter name: <c>"SoftDelete"</c>.
    /// </summary>
    public const string Name = "SoftDelete";
}
