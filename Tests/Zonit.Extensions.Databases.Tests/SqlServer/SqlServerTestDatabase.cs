using Microsoft.Data.SqlClient;
using Zonit.Extensions.Databases.Tests.Integration;

namespace Zonit.Extensions.Databases.Tests.SqlServer;

/// <summary>
/// An empty database on the SQL Server named by <see cref="ServerVariable"/>, dropped when disposed.
/// </summary>
/// <remarks>
/// Set the variable to a connection string without a database, for example
/// <c>Server=(localdb)\MSSQLLocalDB;Integrated Security=True</c> or
/// <c>Server=localhost,1433;User ID=sa;Password=...;TrustServerCertificate=True</c>. Without it the SQL Server tests are
/// skipped; CI sets it to a SQL Server container.
/// </remarks>
public sealed class SqlServerTestDatabase : IIntegrationDatabase
{
    public const string ServerVariable = "ZONIT_TEST_SQLSERVER";

    public static string? Server => Environment.GetEnvironmentVariable(ServerVariable) is { Length: > 0 } value ? value : null;

    public SqlServerTestDatabase()
    {
        var server = Server ?? throw new InvalidOperationException($"{ServerVariable} is not set.");

        Name = $"ZonitTests_{Guid.NewGuid():N}";
        ConnectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = Name }.ConnectionString;

        Execute($"CREATE DATABASE [{Name}]");
    }

    public string Name { get; }

    public string ConnectionString { get; }

    public void Dispose()
    {
        // Pooled connections would keep the database in use.
        SqlConnection.ClearAllPools();
        Execute($"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END");
    }

    public bool TableExists(string table)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand("SELECT COUNT(*) FROM sys.tables WHERE name = @table", connection);
        command.Parameters.AddWithValue("@table", table);
        return (int)command.ExecuteScalar()! == 1;
    }

    public string CountSql(string table) => $"SELECT COUNT(*) AS [Value] FROM {table}";

    /// <summary>
    /// Runs a scalar query in this database.
    /// </summary>
    public T Scalar<T>(string sql)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return (T)command.ExecuteScalar()!;
    }

    /// <summary>
    /// The SQL type of a column as SQL Server reports it, for example <c>varchar(45)</c> or <c>decimal(18,4)</c>.
    /// </summary>
    public string ColumnType(string table, string column)
    {
        using var connection = new SqlConnection(ConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = @table AND COLUMN_NAME = @column
            """, connection);
        command.Parameters.AddWithValue("@table", table);
        command.Parameters.AddWithValue("@column", column);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException($"No column {table}.{column}.");

        var type = reader.GetString(0);
        var nullable = reader.GetString(4) == "YES" ? " NULL" : " NOT NULL";

        return type switch
        {
            "decimal" or "numeric" => $"{type}({reader.GetByte(2)},{reader.GetInt32(3)}){nullable}",
            _ when !reader.IsDBNull(1) => $"{type}({(reader.GetInt32(1) == -1 ? "max" : reader.GetInt32(1))}){nullable}",
            _ => type + nullable,
        };
    }

    private void Execute(string sql)
    {
        using var connection = new SqlConnection(new SqlConnectionStringBuilder(Server!) { InitialCatalog = "master" }.ConnectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
