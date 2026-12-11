using Npgsql;
using System.Data.Common;

namespace Zonit.Extensions.Databases;

/// <summary>
/// PostgreSQL helpers for <see cref="DatabaseOptions"/>.
/// </summary>
internal static class PostgreSqlDatabaseOptionsExtensions
{
    /// <summary>
    /// Builds the PostgreSQL (Npgsql) connection string described by <paramref name="options"/>.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><see cref="DatabaseOptions.Raw"/>, when set, is returned unchanged and every other property is ignored.</item>
    /// <item>Otherwise the string is built with <see cref="NpgsqlConnectionStringBuilder"/>, so values containing
    /// <c>;</c>, <c>=</c> or quotes (typically passwords) are quoted correctly: <see cref="DatabaseOptions.Server"/> as
    /// <c>Host</c>, <see cref="DatabaseOptions.Port"/> when set (else Npgsql's default, 5432),
    /// <see cref="DatabaseOptions.Name"/> as <c>Database</c>, and <see cref="DatabaseOptions.User"/>/
    /// <see cref="DatabaseOptions.Password"/> as <c>Username</c>/<c>Password</c> when not empty.</item>
    /// <item>The keywords in <see cref="DatabaseOptions.Parameters"/> (for example <c>SSL Mode=Require</c>) are applied
    /// last and override the values above.</item>
    /// </list>
    /// </remarks>
    /// <param name="options">The database options.</param>
    /// <returns>The connection string.</returns>
    /// <exception cref="ArgumentException"><see cref="DatabaseOptions.Parameters"/> is not a valid connection string or
    /// contains a keyword Npgsql does not support.</exception>
    public static string ToPostgreSqlConnectionString(this DatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.Raw))
            return options.Raw;

        var builder = new NpgsqlConnectionStringBuilder();

        if (!string.IsNullOrWhiteSpace(options.Server))
            builder.Host = options.Server;

        if (options.Port is > 0 and var port)
            builder.Port = port;

        if (!string.IsNullOrWhiteSpace(options.Name))
            builder.Database = options.Name;

        if (!string.IsNullOrEmpty(options.User))
            builder.Username = options.User;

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
}
