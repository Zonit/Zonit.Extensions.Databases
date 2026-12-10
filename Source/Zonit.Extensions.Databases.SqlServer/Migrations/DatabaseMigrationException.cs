namespace Zonit.Extensions;

/// <summary>
/// Thrown by a database use of a context whose startup migration failed (<see cref="MigrationMode.Gated"/>).
/// <see cref="Exception.InnerException"/> is the cause.
/// </summary>
public sealed class DatabaseMigrationException : InvalidOperationException
{
    /// <summary>
    /// Creates the exception for a failed migration of <paramref name="contextType"/>.
    /// </summary>
    /// <param name="contextType">The DbContext type whose migration failed.</param>
    /// <param name="innerException">The cause.</param>
    public DatabaseMigrationException(Type contextType, Exception? innerException)
        : base(CreateMessage(contextType), innerException)
    {
        ContextType = contextType;
    }

    /// <summary>
    /// The DbContext type whose migration failed.
    /// </summary>
    public Type ContextType { get; }

    private static string CreateMessage(Type contextType)
    {
        ArgumentNullException.ThrowIfNull(contextType);
        return $"Migration of {contextType.Name} failed.";
    }
}
