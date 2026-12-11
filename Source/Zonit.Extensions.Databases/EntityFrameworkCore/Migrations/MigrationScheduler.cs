using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Zonit.Extensions.Databases.Migrations;

/// <summary>
/// Schedules startup migrations across every context type and host in the process.
/// </summary>
/// <remarks>
/// <para>
/// A migration has two phases:
/// </para>
/// <list type="number">
/// <item><description>
/// <b>Check.</b> Read the context's pending migrations. Checks of all contexts run concurrently, at most
/// <see cref="MaxConcurrentChecks"/> at a time, and create nothing (a database that does not exist yet has every
/// migration pending). A context with nothing pending is done here: after a restart, every context opens as soon as its
/// own check has finished.
/// </description></item>
/// <item><description>
/// <b>Apply.</b> Migrations of one database run one at a time, in the order the contexts started (registration order
/// for the host start); migrations of different databases run in parallel. So a database that does not exist yet is
/// created once, by the first migration in its lane. Concurrent <c>CREATE DATABASE</c> is the race this prevents, and
/// the database serializes the migrations of one database anyway (EF Core's migration lock: <c>sp_getapplock</c> on
/// SQL Server, a lock table on PostgreSQL).
/// </description></item>
/// </list>
/// </remarks>
internal static class MigrationScheduler
{
    /// <summary>
    /// How many pending-migration checks run at the same time.
    /// </summary>
    /// <remarks>
    /// A check is a connection open and one or two small queries, so it is I/O-bound. Eight overlapping checks hide the
    /// round-trip latency of a few dozen contexts, while keeping the burst of new physical connections at startup (each
    /// a login, often with TLS) and the pressure on the thread pool small. The SqlClient pool allows 100 connections.
    /// </remarks>
    public const int MaxConcurrentChecks = 8;

    private static readonly SemaphoreSlim Checks = new(MaxConcurrentChecks, MaxConcurrentChecks);
    private static readonly ConcurrentDictionary<string, DatabaseLane> Lanes = new(StringComparer.Ordinal);
    private static readonly AsyncLocal<MigrationScope?> Scope = new();

    /// <summary>
    /// The migration the current flow applies, or <see langword="null"/> outside one.
    /// </summary>
    public static MigrationScope? Current
    {
        get => Scope.Value;
        set => Scope.Value = value;
    }

    /// <summary>
    /// Takes the next place in the lane of <paramref name="database"/> for a migration of <paramref name="context"/>.
    /// </summary>
    public static MigrationTicket TakeTicket(string database, Type context)
        => Lanes.GetOrAdd(database, static _ => new DatabaseLane()).Take(context);

    /// <summary>
    /// Waits for a check slot; the caller must call <see cref="ExitCheck"/> once it has one.
    /// </summary>
    public static Task EnterCheckAsync(CancellationToken cancellationToken) => Checks.WaitAsync(cancellationToken);

    public static void ExitCheck() => Checks.Release();
}

/// <summary>
/// The migration a flow applies: its context and database.
/// </summary>
internal sealed record MigrationScope(Type Context, string Database);

/// <summary>
/// The migrations of one database, one at a time in ticket order.
/// </summary>
internal sealed class DatabaseLane
{
    private readonly Lock _sync = new();
    private readonly HashSet<Type> _contexts = [];
    private Task _tail = Task.CompletedTask;

    public MigrationTicket Take(Type context)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_sync)
        {
            var previous = _tail;
            _tail = done.Task;
            return new MigrationTicket(previous, done, repeated: !_contexts.Add(context));
        }
    }
}

/// <summary>
/// A place in a <see cref="DatabaseLane"/>. The tasks of a lane only ever complete successfully, whatever the outcome
/// of the migrations, so one failed migration does not block the next.
/// </summary>
/// <param name="previous">Completes when the previous place in the lane has been released.</param>
/// <param name="done">Completed when this place has been released and every earlier one too.</param>
/// <param name="repeated">
/// Whether a migration of the same context type took a place in this lane before (another host in the process): it
/// may have applied this context's migrations meanwhile.
/// </param>
internal sealed class MigrationTicket(Task previous, TaskCompletionSource done, bool repeated)
{
    /// <inheritdoc cref="MigrationTicket(Task, TaskCompletionSource, bool)" path="/param[@name='repeated']"/>
    public bool Repeated { get; } = repeated;

    /// <summary>
    /// Completes when every earlier migration of this database has finished.
    /// </summary>
    public Task WaitForTurnAsync(CancellationToken cancellationToken) => previous.WaitAsync(cancellationToken);

    /// <summary>
    /// Lets the next migration of this database run once the earlier ones have finished. Call it once, whatever the
    /// outcome.
    /// </summary>
    public void Release()
        => previous.ContinueWith(
            static (_, state) => ((TaskCompletionSource)state!).TrySetResult(),
            done,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
}

/// <summary>
/// Identifies the database a context migrates: the server and database name of its connection, normalized.
/// </summary>
/// <remarks>
/// <para>
/// The data source (<c>Data Source</c>, <c>Server</c>, <c>Address</c>, <c>Addr</c>, <c>Network Address</c>, and
/// <c>Host</c> or <c>Filename</c> for other providers) and the database (<c>Initial Catalog</c>, <c>Database</c>),
/// case-insensitive. For the server: without the protocol prefix and the default port 1433, with <c>.</c>,
/// <c>(local)</c>, <c>localhost</c>, <c>127.0.0.1</c> and the machine name as one host; <c>(localdb)\Instance</c> stays as
/// it is. PostgreSQL: <c>Host</c>, with <c>Port</c> unless it is the default 5432. Sqlite: the file. A connection string
/// that does not parse is its own key, as a whole.
/// </para>
/// <para>
/// Two contexts whose connections name the same database differently (an IP address and a DNS name) get different keys
/// and are not serialized with each other. Contexts whose connection is not known when the migration starts share one
/// lane.
/// </para>
/// <para>
/// The key is read on the host's start thread, so the connection string is parsed here rather than by SqlClient:
/// <c>SqlConnection</c> and <c>SqlConnectionStringBuilder</c> cost tens of milliseconds on first use (they are not
/// precompiled), and <c>DbConnectionStringBuilder</c>'s <c>DynamicallyAccessedMembers</c> annotation keeps every member of
/// <c>SqlConnectionStringBuilder</c> in a trimmed app, with a dozen trim warnings from SqlClient.
/// </para>
/// </remarks>
internal static class DatabaseKey
{
    private static readonly string[] ServerKeywords = ["data source", "server", "address", "addr", "network address", "host", "filename"];
    private static readonly string[] DatabaseKeywords = ["initial catalog", "database"];

    public static string Of(DbContextOptions options)
    {
        var relational = options.Extensions.OfType<RelationalOptionsExtension>().FirstOrDefault();

        if (relational?.Connection is { } connection)
        {
            return connection.ConnectionString is { Length: > 0 } fromConnection
                ? FromConnectionString(fromConnection)
                : Combine(NormalizeServer(connection.DataSource), connection.Database);
        }

        return relational?.ConnectionString is { Length: > 0 } connectionString
            ? FromConnectionString(connectionString)
            : string.Empty;
    }

    public static string FromConnectionString(string connectionString)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        if (!TryParse(connectionString, values))
            return connectionString.Trim().ToLowerInvariant();

        var server = Find(values, ServerKeywords);

        // Npgsql (and other providers) give the port as its own keyword; SqlClient has none and puts it after a comma.
        if (server is not null
            && !server.Contains(',')
            && values.TryGetValue("port", out var port)
            && port.Trim() is { Length: > 0 } explicitPort
            && explicitPort != DefaultPostgreSqlPort)
        {
            server = $"{server},{explicitPort}";
        }

        return Combine(NormalizeServer(server), Find(values, DatabaseKeywords));
    }

    private const string DefaultPostgreSqlPort = "5432";

    /// <summary>
    /// Reads a connection string in the syntax SqlClient and the other ADO.NET providers use: <c>key=value</c> pairs
    /// separated by <c>;</c>, a value optionally quoted with <c>"</c> or <c>'</c> (a doubled quote inside is one
    /// quote), <c>==</c> in a key for a literal <c>=</c>, whitespace around keys and values ignored, the last value of a
    /// key winning.
    /// </summary>
    /// <returns><see langword="false"/> if the string is malformed.</returns>
    internal static bool TryParse(string connectionString, Dictionary<string, string> values)
    {
        var text = connectionString.AsSpan();
        var i = 0;

        while (true)
        {
            while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] == ';'))
                i++;

            if (i == text.Length)
                return true;

            // The key, up to a single '='.
            var key = new System.Text.StringBuilder();
            while (true)
            {
                if (i == text.Length || text[i] == ';')
                    return false;

                if (text[i] == '=')
                {
                    if (i + 1 < text.Length && text[i + 1] == '=')
                    {
                        key.Append('=');
                        i += 2;
                        continue;
                    }

                    i++;
                    break;
                }

                key.Append(text[i++]);
            }

            while (i < text.Length && char.IsWhiteSpace(text[i]))
                i++;

            string value;
            if (i < text.Length && text[i] is '"' or '\'')
            {
                var quote = text[i++];
                var quoted = new System.Text.StringBuilder();
                while (true)
                {
                    if (i == text.Length)
                        return false;

                    if (text[i] == quote)
                    {
                        if (i + 1 < text.Length && text[i + 1] == quote)
                        {
                            quoted.Append(quote);
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    quoted.Append(text[i++]);
                }

                while (i < text.Length && char.IsWhiteSpace(text[i]))
                    i++;

                if (i < text.Length && text[i] != ';')
                    return false;

                value = quoted.ToString();
            }
            else
            {
                var start = i;
                while (i < text.Length && text[i] != ';')
                    i++;

                value = text[start..i].Trim().ToString();
            }

            var name = key.ToString().Trim();
            if (name.Length == 0)
                return false;

            values[name] = value;
        }
    }

    internal static string NormalizeServer(string? dataSource)
    {
        var server = (dataSource ?? string.Empty).Trim().ToLowerInvariant();

        foreach (var protocol in (ReadOnlySpan<string>)["tcp:", "np:", "lpc:", "admin:"])
        {
            if (server.StartsWith(protocol, StringComparison.Ordinal))
            {
                server = server[protocol.Length..];
                break;
            }
        }

        var port = string.Empty;
        if (server.IndexOf(',') is >= 0 and var comma)
        {
            port = server[(comma + 1)..].Trim();
            server = server[..comma].Trim();
            if (port == "1433")
                port = string.Empty;
        }

        var instance = string.Empty;
        if (server.IndexOf('\\') is >= 0 and var backslash)
        {
            instance = server[backslash..];
            server = server[..backslash];
        }

        if (server is "." or "(local)" or "localhost" or "127.0.0.1" or "::1" || server == Environment.MachineName.ToLowerInvariant())
            server = "localhost";

        return port.Length > 0 ? $"{server}{instance},{port}" : server + instance;
    }

    private static string Combine(string? server, string? database)
        => $"{(server ?? string.Empty).Trim().ToLowerInvariant()}|{(database ?? string.Empty).Trim().ToLowerInvariant()}";

    private static string? Find(Dictionary<string, string> values, string[] keywords)
    {
        foreach (var keyword in keywords)
        {
            if (values.TryGetValue(keyword, out var value) && value.Length > 0)
                return value;
        }

        return null;
    }
}
