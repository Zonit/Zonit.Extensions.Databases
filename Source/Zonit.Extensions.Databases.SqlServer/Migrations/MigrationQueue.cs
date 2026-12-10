namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// Runs startup migrations one at a time in the process, across every context type and host, in the order they were
/// queued.
/// </summary>
/// <remarks>
/// <para>
/// Contexts often share one physical database. Migrated concurrently, they race. On SQL Server each migrator creates a
/// missing database (<c>Database '...' already exists</c>), and one context's pending-migration reads interleave with
/// another context's DDL. All modes use this queue, so the race cannot occur in any of them.
/// </para>
/// <para>
/// A context's migration never uses another context, so running one at a time cannot deadlock. A migration that does
/// use another context still waiting for its own migration fails with an error instead of waiting forever (see
/// <see cref="MigrationGate{TContext}"/>).
/// </para>
/// <para>
/// The turn is a <see cref="SemaphoreSlim"/>, whose asynchronous waiters are served first come, first served. The
/// hosted services queue their context when the host starts them, so migrations run in registration order.
/// </para>
/// </remarks>
internal static class MigrationQueue
{
    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static readonly AsyncLocal<Type?> Running = new();

    /// <summary>
    /// The context whose migration the current flow runs, or <see langword="null"/> outside a migration.
    /// </summary>
    public static Type? Current => Running.Value;

    /// <summary>
    /// Takes a place in the queue at once and completes when it is the caller's turn. A caller whose wait completed
    /// successfully holds the turn and must pass it to <see cref="RunTurnAsync"/>.
    /// </summary>
    public static Task WaitTurnAsync(CancellationToken cancellationToken) => Turn.WaitAsync(cancellationToken);

    /// <summary>
    /// Runs <paramref name="migration"/> in the turn the caller holds, then passes the turn on.
    /// </summary>
    public static async Task RunTurnAsync(Type contextType, Func<Task> migration)
    {
        try
        {
            Running.Value = contextType;
            await migration().ConfigureAwait(false);
        }
        finally
        {
            Turn.Release();
        }
    }

    /// <summary>
    /// Queues <paramref name="migration"/>, waits for its turn and runs it.
    /// </summary>
    public static async Task RunAsync(Type contextType, Func<CancellationToken, Task> migration, CancellationToken cancellationToken)
    {
        await WaitTurnAsync(cancellationToken).ConfigureAwait(false);
        await RunTurnAsync(contextType, () => migration(cancellationToken)).ConfigureAwait(false);
    }
}
