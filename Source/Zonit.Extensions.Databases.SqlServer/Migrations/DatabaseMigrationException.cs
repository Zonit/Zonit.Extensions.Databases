namespace Zonit.Extensions;

/// <summary>
/// Thrown by a database use of a context whose startup migration failed (<see cref="MigrationMode.Gated"/>).
/// <see cref="Exception.InnerException"/> is the cause.
/// </summary>
/// <param name="contextType">The DbContext type whose migration failed.</param>
/// <param name="innerException">The cause.</param>
public sealed class DatabaseMigrationException(Type contextType, Exception? innerException)
    : InvalidOperationException(CreateMessage(contextType), innerException)
{
    /// <summary>
    /// The DbContext type whose migration failed.
    /// </summary>
    public Type ContextType { get; } = contextType;

    private static string CreateMessage(Type contextType)
    {
        ArgumentNullException.ThrowIfNull(contextType);
        return $"Migration of {contextType.Name} failed.";
    }
}
