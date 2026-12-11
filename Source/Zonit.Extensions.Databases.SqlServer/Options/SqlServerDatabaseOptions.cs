namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// The SQL Server settings of a context: the connection (<see cref="DatabaseOptions"/>) and SQL Server's own settings.
/// Bound from the <c>Database</c> section, with a context's <c>Database:Contexts:{ContextTypeName}</c> section over it,
/// key by key.
/// </summary>
/// <remarks>
/// <c>AddDbSqlServer</c> and <c>AddDbContextSqlServer</c> read it; configure it in code with
/// <c>services.Configure&lt;SqlServerDatabaseOptions&gt;(...)</c>. <see cref="DatabaseOptions"/> is bound from the same
/// section for applications that read the shared settings, but configuring that class in code does not change the
/// connection.
/// </remarks>
public class SqlServerDatabaseOptions : DatabaseOptions
{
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
