namespace Zonit.Extensions.Databases;

/// <summary>
/// How <c>DeleteAsync</c> and <c>DeleteRangeAsync</c> delete: permanently (the default), or by marking the row
/// deleted.
/// </summary>
/// <remarks>
/// <para>A delete removes the row unless the call asks for <see cref="Soft"/>, whatever the entity implements. A
/// soft delete is a decision of the call, not of the entity type: an entity that is archived or in a trash keeps
/// that as its own state, and deleting it deletes it.</para>
/// <para>Up to 1.1.x the repository soft-deleted every <see cref="ISoftDeletable"/> entity unless the call passed
/// <c>forceDelete: true</c>. That parameter is gone, so a call that passes it, by name or by position, no longer
/// compiles instead of silently changing meaning.</para>
/// </remarks>
public enum DeleteMode
{
    /// <summary>
    /// Removes the row. Rows that reference it follow the database's delete rule (cascade, set null, or an error).
    /// </summary>
    Hard = 0,

    /// <summary>
    /// Sets <see cref="ISoftDeletable.DeletedAt"/> and calls <see cref="ISoftDeletable.OnSoftDelete"/>; the row stays
    /// in the table and reads no longer return it. The entity has to implement <see cref="ISoftDeletable"/>, otherwise
    /// the call throws <see cref="System.ArgumentException"/>.
    /// </summary>
    Soft = 1,
}
