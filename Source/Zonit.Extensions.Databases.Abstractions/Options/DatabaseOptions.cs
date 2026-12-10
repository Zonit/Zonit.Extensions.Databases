namespace Zonit.Extensions.Databases;

/// <summary>
/// Database connection options, bound from the <c>Database</c> configuration section. A context's own
/// <c>Database:Contexts:{ContextTypeName}</c> section overrides them, key by key, for that context.
/// </summary>
/// <remarks>
/// The options are read when the DbContext options are built (once per application for a pooled or factory-registered
/// context), so a change needs a restart.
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
    /// Port number. Default: 1433.
    /// </summary>
    /// <remarks>
    /// SQL Server: a port other than 1433 is added to the server as <c>server,port</c>, unless <see cref="Server"/>
    /// already contains one (<c>host,port</c>).
    /// </remarks>
    public int Port { get; init; } = 1433;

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

    /// <summary>
    /// SQL Server compatibility level EF Core generates SQL for, for example <c>150</c> (SQL Server 2019),
    /// <c>160</c> (2022) or <c>170</c> (2025). Default: <see langword="null"/>, EF Core's default, which is 160 since
    /// EF Core 11.
    /// </summary>
    /// <remarks>
    /// Set it to the compatibility level of the database when that is lower than 160 (SQL Server 2019, or a newer
    /// server whose database is kept at a lower level): with 160 EF Core generates SQL such as <c>LEAST</c>/<c>GREATEST</c>
    /// that older levels reject. It only changes the SQL EF Core generates, not the database.
    /// </remarks>
    public int? CompatibilityLevel { get; init; }
}
