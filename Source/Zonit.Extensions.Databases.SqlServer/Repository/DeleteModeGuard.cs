namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// Checks the <see cref="DeleteMode"/> a delete was called with before anything is read or written.
/// </summary>
internal static class DeleteModeGuard
{
    /// <summary>
    /// Throws for a value that is not a <see cref="DeleteMode"/>, and for <see cref="DeleteMode.Soft"/> when
    /// <paramref name="entityType"/> cannot be soft-deleted.
    /// </summary>
    public static void Validate(DeleteMode mode, Type entityType)
    {
        switch (mode)
        {
            case DeleteMode.Hard:
                return;
            case DeleteMode.Soft when typeof(ISoftDeletable).IsAssignableFrom(entityType):
                return;
            case DeleteMode.Soft:
                throw NotSoftDeletable(entityType);
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Not a DeleteMode value.");
        }
    }

    /// <summary>
    /// The error for <see cref="DeleteMode.Soft"/> on an entity that does not implement <see cref="ISoftDeletable"/>.
    /// </summary>
    public static ArgumentException NotSoftDeletable(Type entityType) => new(
        $"DeleteMode.Soft needs {entityType.Name} to implement ISoftDeletable: it has no DeletedAt to set. "
        + "Delete it with DeleteMode.Hard (the default), or implement ISoftDeletable.",
        "mode");
}
