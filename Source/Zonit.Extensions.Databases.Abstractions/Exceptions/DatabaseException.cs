namespace Zonit.Extensions.Databases;

/// <summary>
/// A database configuration or usage error reported by Zonit.Extensions.Databases.
/// </summary>
public class DatabaseException(string message) : Exception(message);
