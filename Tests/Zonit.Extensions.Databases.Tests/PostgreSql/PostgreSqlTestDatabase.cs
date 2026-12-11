using Npgsql;
using Zonit.Extensions.Databases.Tests.Integration;

namespace Zonit.Extensions.Databases.Tests.PostgreSql;

/// <summary>
/// An empty database on the PostgreSQL server named by <see cref="ServerVariable"/>, dropped when disposed.
/// </summary>
/// <remarks>
/// Set the variable to a connection string without a database, for example
/// <c>Host=localhost;Username=postgres;Password=...</c>. Without it the PostgreSQL tests are skipped; CI sets it to a
/// PostgreSQL container.
/// </remarks>
public sealed class PostgreSqlTestDatabase : IIntegrationDatabase
{
    public const string ServerVariable = "ZONIT_TEST_POSTGRESQL";

    public static string? Server => Environment.GetEnvironmentVariable(ServerVariable) is { Length: > 0 } value ? value : null;

    public PostgreSqlTestDatabase()
    {
        var server = Server ?? throw new InvalidOperationException($"{ServerVariable} is not set.");

        Name = $"zonit_tests_{Guid.NewGuid():N}";
        ConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = Name }.ConnectionString;

        Execute($"CREATE DATABASE \"{Name}\"");
    }

    public string Name { get; }

    public string ConnectionString { get; }

    public void Dispose()
    {
        // Pooled connections would keep the database in use; FORCE ends any other session.
        NpgsqlConnection.ClearAllPools();
        Execute($"DROP DATABASE IF EXISTS \"{Name}\" WITH (FORCE)");
    }

    public T Scalar<T>(string sql)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        return (T)command.ExecuteScalar()!;
    }

    public string ColumnType(string table, string column)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            """
            SELECT data_type, character_maximum_length, numeric_precision, numeric_scale, is_nullable
            FROM information_schema.columns
            WHERE table_schema = current_schema() AND table_name = @table AND column_name = @column
            """, connection);
        command.Parameters.AddWithValue("table", table);
        command.Parameters.AddWithValue("column", column);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException($"No column {table}.{column}.");

        var nullable = reader.GetString(4) == "YES" ? " NULL" : " NOT NULL";

        // Spelled as SQL Server reports the same facets, so one expectation covers both providers.
        return reader.GetString(0) switch
        {
            "numeric" => $"decimal({reader.GetInt32(2)},{reader.GetInt32(3)}){nullable}",
            "character varying" when !reader.IsDBNull(1) => $"varchar({reader.GetInt32(1)}){nullable}",
            "character" when !reader.IsDBNull(1) => $"char({reader.GetInt32(1)}){nullable}",
            var type => type + nullable,
        };
    }

    public bool TableExists(string table)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT COUNT(*)::int FROM information_schema.tables WHERE table_schema = current_schema() AND lower(table_name) = lower(@table)",
            connection);
        command.Parameters.AddWithValue("table", table);
        return (int)command.ExecuteScalar()! == 1;
    }

    // An unquoted name folds to lower case, as in the CREATE TABLE of the test migrations.
    public string CountSql(string table) => $"SELECT COUNT(*)::int AS \"Value\" FROM {table}";

    private static void Execute(string sql)
    {
        using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server!) { Database = "postgres" }.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
