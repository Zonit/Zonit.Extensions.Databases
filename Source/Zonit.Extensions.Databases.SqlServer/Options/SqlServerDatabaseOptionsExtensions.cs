using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Zonit.Extensions.Databases;

/// <summary>
/// SQL Server helpers for <see cref="DatabaseOptions"/>.
/// </summary>
internal static class SqlServerDatabaseOptionsExtensions
{
    /// <summary>
    /// The SQL Server default port; it is not written into the connection string.
    /// </summary>
    private const int DefaultSqlServerPort = 1433;

    /// <summary>
    /// Builds the SQL Server connection string described by <paramref name="options"/>.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><see cref="DatabaseOptions.Raw"/>, when set, is returned unchanged and every other property is ignored.</item>
    /// <item>Otherwise the string is built with <see cref="SqlConnectionStringBuilder"/>, so values containing
    /// <c>;</c>, <c>=</c> or quotes (typically passwords) are quoted correctly: <see cref="DatabaseOptions.Server"/>
    /// (with <see cref="DatabaseOptions.Port"/> as <c>server,port</c> unless it is unset, 1433, or the server already names a
    /// port), <see cref="DatabaseOptions.Name"/>, and <see cref="DatabaseOptions.User"/>/<see cref="DatabaseOptions.Password"/>
    /// when not empty.</item>
    /// <item>The keywords in <see cref="DatabaseOptions.Parameters"/> are applied last and override the values above.</item>
    /// </list>
    /// </remarks>
    /// <param name="options">The database options.</param>
    /// <returns>The connection string.</returns>
    /// <exception cref="ArgumentException"><see cref="DatabaseOptions.Parameters"/> is not a valid connection string or
    /// contains a keyword SQL Server does not support.</exception>
    public static string ToSqlServerConnectionString(this DatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.Raw))
            return options.Raw;

        var builder = new SqlConnectionStringBuilder();

        if (!string.IsNullOrWhiteSpace(options.Server))
            builder.DataSource = WithPort(options.Server, options.Port);

        if (!string.IsNullOrWhiteSpace(options.Name))
            builder.InitialCatalog = options.Name;

        if (!string.IsNullOrEmpty(options.User))
            builder.UserID = options.User;

        if (!string.IsNullOrEmpty(options.Password))
            builder.Password = options.Password;

        if (!string.IsNullOrWhiteSpace(options.Parameters))
        {
            // Parsed generically first, so only the keywords actually written are copied over.
            var parameters = new DbConnectionStringBuilder { ConnectionString = options.Parameters };

            foreach (string keyword in parameters.Keys)
            {
                builder[keyword] = parameters[keyword];
            }
        }

        return builder.ConnectionString;
    }

    private static string WithPort(string server, int? port)
    {
        if (port is null or <= 0 or DefaultSqlServerPort || server.Contains(','))
            return server;

        return $"{server},{port}";
    }
}
