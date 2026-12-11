namespace Zonit.Extensions.Databases;

/// <summary>
/// Database connection options, bound from the <c>Database</c> configuration section. A context's own
/// <c>Database:Contexts:{ContextTypeName}</c> section overrides them, key by key, for that context.
/// </summary>
/// <remarks>
/// <para>
/// Each provider reads its own options class, which adds the provider's settings to these and is bound from the same
/// sections: <c>SqlServerDatabaseOptions</c> (Zonit.Extensions.Databases.SqlServer) and
/// <c>PostgreSqlDatabaseOptions</c> (Zonit.Extensions.Databases.PostgreSql).
/// </para>
/// <para>
/// The options are read when the DbContext options are built (once per application for a pooled or factory-registered
/// context), so a change needs a restart.
/// </para>
/// </remarks>
public class DatabaseOptions
{
    /// <summary>
    /// Raw connection string. <br/>
    /// If set, <see cref="Server"/>, <see cref="Port"/>, <see cref="Name"/>, <see cref="User"/>, <see cref="Password"/>
    /// and <see cref="Parameters"/> are ignored.
    /// </summary>
    public string? Raw { get; init; }

    /// <summary>
    /// Server address
    /// </summary>
    public string Server { get; init; } = string.Empty;

    /// <summary>
    /// Port number. Default: <see langword="null"/>, the provider's default port (SQL Server 1433, PostgreSQL 5432).
    /// </summary>
    /// <remarks>
    /// SQL Server: a port other than 1433 is added to the server as <c>server,port</c>, unless <see cref="Server"/>
    /// already contains one (<c>host,port</c>). PostgreSQL: written as the <c>Port</c> keyword.
    /// </remarks>
    public int? Port { get; init; }

    /// <summary>
    /// Database name
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// User name. Leave empty for integrated security (set it in <see cref="Parameters"/>).
    /// </summary>
    public string User { get; init; } = string.Empty;

    /// <summary>
    /// Password
    /// </summary>
    public string Password { get; init; } = string.Empty;

    /// <summary>
    /// Additional connection string keywords, for example <c>Encrypt=True;TrustServerCertificate=True</c>.
    /// A keyword set here overrides the value built from the other properties.
    /// </summary>
    public string Parameters { get; set; } = string.Empty;
}
