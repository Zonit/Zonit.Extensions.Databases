using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Zonit.Extensions.Databases.Tests.Infrastructure;

/// <summary>
/// Runs a provider's queries without a server: the connection is never opened, every query returns no rows (and
/// every scalar 0), and the SQL is recorded. Shows what the repository sends to SQL Server or PostgreSQL. A
/// <c>COUNT</c> query returns <see cref="Count"/>.
/// </summary>
public sealed class OfflineSql : DbConnectionInterceptor, IDbCommandInterceptor
{
    private readonly List<string> _commands = [];

    public IReadOnlyList<string> Commands
    {
        get
        {
            lock (_commands)
                return [.. _commands];
        }
    }

    public string Last => Commands[^1];

    /// <summary>
    /// What a <c>SELECT COUNT(*)</c> returns.
    /// </summary>
    public int Count { get; set; }

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        => InterceptionResult.Suppress();

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(InterceptionResult.Suppress());

    public InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        => InterceptionResult<DbDataReader>.SuppressWithResult(Record(command, Reader(command)));

    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(Record(command, Reader(command))));

    public InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        => InterceptionResult<object>.SuppressWithResult(Record<object>(command, 0));

    public ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(InterceptionResult<object>.SuppressWithResult(Record<object>(command, 0)));

    public InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        => InterceptionResult<int>.SuppressWithResult(Record(command, 0));

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(Record(command, 0)));

    private T Record<T>(DbCommand command, T result)
    {
        lock (_commands)
            _commands.Add(command.CommandText);
        return result;
    }

    private DbDataReader Reader(DbCommand command)
    {
        if (!command.CommandText.TrimStart().StartsWith("SELECT COUNT(*)", StringComparison.OrdinalIgnoreCase))
            return Empty();

        var table = new DataTable();
        table.Columns.Add("Value", typeof(int));
        table.Rows.Add(Count);
        return table.CreateDataReader();
    }

    // No rows, but enough columns for EF Core's buffered reader (split queries), which checks the field count.
    private static DbDataReader Empty()
    {
        var table = new DataTable();
        for (var i = 0; i < 64; i++)
            table.Columns.Add($"c{i}", typeof(object));
        return table.CreateDataReader();
    }
}
