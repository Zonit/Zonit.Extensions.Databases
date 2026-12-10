namespace Zonit.Extensions.Databases;

/// <summary>
/// Interface for entities that can be soft-deleted: marked deleted instead of removed.
/// </summary>
/// <remarks>
/// <para>
/// <c>SoftDeleteAsync(entity)</c>, <c>SoftDeleteAsync(id)</c> and <c>SoftDeleteRangeAsync()</c>
/// (<see cref="SoftDeleteExtensions"/>) set <see cref="DeletedAt"/> and call <see cref="OnSoftDelete"/>; they compile
/// only for entities that implement this interface. <c>DeleteAsync</c> and <c>DeleteRangeAsync</c> always remove the
/// row, also of these entities. Reads hide soft-deleted rows (the <c>"SoftDelete"</c> query filter);
/// <c>WithDeleted()</c> and <c>OnlyDeleted()</c> show them, and <c>RestoreAsync</c> clears <see cref="DeletedAt"/>.
/// </para>
/// <para>
/// Up to 1.1.x <c>DeleteAsync</c> soft-deleted these entities unless the call passed <c>forceDelete: true</c>. In 11.0
/// <c>DeleteAsync(entity)</c> still compiles and removes the row: call <c>SoftDeleteAsync</c> where it should stay.
/// </para>
/// <para>
/// Override <see cref="OnSoftDelete"/> to add custom logic (e.g., change status, clear relationships).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public class Blog : ISoftDeletable
/// {
///     public Guid Id { get; set; }
///     public string Title { get; set; }
///     public string Status { get; set; } = "active";
///     public DateTimeOffset? DeletedAt { get; set; }
///     
///     public void OnSoftDelete()
///     {
///         Status = "deleted";
///     }
/// }
/// 
/// // Usage:
/// await repo.SoftDeleteAsync(blog);  // Soft delete (sets DeletedAt + calls OnSoftDelete)
/// await repo.DeleteAsync(blog);      // Hard delete (permanent removal)
/// </code>
/// </example>
public interface ISoftDeletable
{
    /// <summary>
    /// Gets or sets the deletion timestamp.
    /// Null means the entity is not deleted.
    /// </summary>
    DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Called during soft delete to perform additional cleanup or state changes.
    /// Override this method to add custom logic like changing status, clearing relationships, etc.
    /// </summary>
    /// <remarks>
    /// This method is called after <see cref="DeletedAt"/> is set but before SaveChanges.
    /// Default implementation does nothing.
    /// </remarks>
    void OnSoftDelete() { }
}
