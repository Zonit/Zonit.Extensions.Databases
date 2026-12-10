using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// What the application does with the startup migrations of a context. Resolved once, at runtime.
/// </summary>
internal enum MigrationPlan
{
    /// <summary>No startup migration: none registered, or <c>AutoMigrate</c> resolved to false.</summary>
    None,

    /// <summary><see cref="MigrationMode.Gated"/>.</summary>
    Gated,

    /// <summary><see cref="MigrationMode.Blocking"/>, chosen or as the fallback of an unwired gate.</summary>
    Blocking,

    /// <summary><see cref="MigrationMode.Background"/>.</summary>
    Background,
}

/// <summary>
/// Registered by <c>AddDbMigrationSqlServer</c>: marks <typeparamref name="TContext"/> for startup migrations and
/// carries the migration routine, so that its dynamic-code requirement stays on the registration method. The routine
/// applies the pending migrations; its caller holds the <see cref="MigrationQueue"/> turn.
/// </summary>
internal sealed class MigrationRegistration<TContext>(Func<IDbContextFactory<TContext>, ILogger?, CancellationToken, Task> migrate)
    where TContext : DbContext
{
    public Func<IDbContextFactory<TContext>, ILogger?, CancellationToken, Task> Migrate { get; } = migrate;
}

/// <summary>
/// Runs the registered migration with the application's context factory. Constructed by the container, and resolved
/// only when the migration starts: resolving the factory earlier, from inside the context options, would be circular.
/// </summary>
internal sealed class MigrationRunner<TContext>(IDbContextFactory<TContext> contextFactory, MigrationRegistration<TContext> registration)
    where TContext : DbContext
{
    public Task RunAsync(ILogger? logger, CancellationToken cancellationToken)
        => registration.Migrate(contextFactory, logger, cancellationToken);
}

/// <summary>
/// The <see cref="MigrationMode.Gated"/> gate of one context type, one per service provider. Database uses wait on it
/// (through <see cref="MigrationGateInterceptor{TContext}"/>) until the migration has been applied.
/// </summary>
/// <remarks>
/// <para>
/// The settings are resolved, and the migration started, once and lazily: by whichever comes first of the host
/// start (<see cref="Backgrounds.GatedMigrationEvent{TContext}"/>) and the first database use that finds the gate
/// closed. So a database use before the host starts (seeding in <c>Program.cs</c>) runs the migration and waits for it
/// instead of hanging.
/// </para>
/// <para>
/// The migration runs on its own flow, which bypasses the gate (an <see cref="AsyncLocal{T}"/>): otherwise its own
/// connections would wait for it.
/// </para>
/// <para>
/// Migrations run one at a time in the process (<see cref="MigrationQueue"/>). Starting the migration takes its place in
/// the queue at once, so contexts migrate in the order their migrations started, which is registration order for the
/// host start. Each gate opens as soon as its own migration has been applied. A migration that uses another context
/// whose gate is still closed fails at once: that context is queued behind it, so the wait would never end.
/// </para>
/// <para>
/// In every plan other than <see cref="MigrationPlan.Gated"/> the gate is open from the start. At design time
/// (<see cref="EF.IsDesignTime"/>: <c>dotnet ef</c>, Package Manager Console) the plan is
/// <see cref="MigrationPlan.None"/>: the tools manage the schema themselves.
/// </para>
/// </remarks>
internal sealed class MigrationGate<TContext> : IMigrationGate, IDisposable
    where TContext : DbContext
{
    private readonly IServiceProvider _services;
    private readonly object _sync = new();
    private readonly AsyncLocal<bool> _bypass = new();
    private readonly CancellationTokenSource _stopping = new();

    // Null until the gate is resolved as open (Task.CompletedTask) or the gated migration has started (the migration).
    // The gate is open once this task has completed successfully.
    private volatile Task? _gate;
    private MigrationPlan? _plan;
    private ILogger? _logger;

    public MigrationGate(IServiceProvider services)
    {
        _services = services;
    }

    /// <summary>
    /// The name of the per-context <see cref="MigrationOptions"/>.
    /// </summary>
    public static string OptionsName { get; } = typeof(TContext).FullName ?? typeof(TContext).Name;

    /// <summary>
    /// Whether database uses may proceed without waiting. The interceptor's fast path.
    /// </summary>
    public bool IsOpen => _gate is { IsCompletedSuccessfully: true };

    public Type ContextType => typeof(TContext);

    /// <summary>
    /// The state for the health check. Resolves the plan if needed, without starting the migration.
    /// </summary>
    public MigrationGateState GetState(out Exception? failure)
    {
        failure = null;

        var gate = _gate;
        if (gate is null)
            return Resolve() == MigrationPlan.Gated ? MigrationGateState.Closed : MigrationGateState.Open;

        if (gate.IsCompletedSuccessfully)
            return MigrationGateState.Open;

        if (!gate.IsCompleted)
            return MigrationGateState.Closed;

        failure = gate.Exception?.GetBaseException()
            ?? new OperationCanceledException($"The migration of {typeof(TContext).Name} was cancelled.");
        return MigrationGateState.Faulted;
    }

    /// <summary>
    /// Resolves the plan without starting the migration.
    /// </summary>
    /// <param name="wired">
    /// Whether database uses go through this gate; <see langword="null"/> to find out from the context options.
    /// </param>
    public MigrationPlan Resolve(bool? wired = null)
    {
        lock (_sync)
        {
            if (_plan is { } resolved)
                return resolved;
        }

        // Outside the lock: building the context options runs application code.
        var (autoMigrate, mode) = ReadSettings();
        var isWired = autoMigrate && mode == MigrationMode.Gated && (wired ?? IsWired());

        lock (_sync)
        {
            if (_plan is { } resolved)
                return resolved;

            var plan = Decide(autoMigrate, mode, isWired);
            if (plan != MigrationPlan.Gated)
                _gate = Task.CompletedTask;

            _plan = plan;
            return plan;
        }
    }

    /// <summary>
    /// Resolves the plan and, for <see cref="MigrationPlan.Gated"/>, starts the migration if it has not started yet.
    /// </summary>
    /// <returns>The task the gate waits for: completed successfully when open.</returns>
    public Task Open(bool? wired = null)
    {
        var gate = _gate;
        if (gate is not null)
            return gate;

        if (Resolve(wired) != MigrationPlan.Gated)
            return _gate!;

        lock (_sync)
        {
            return _gate ??= StartMigration();
        }
    }

    /// <summary>
    /// Blocks until the gate is open. Returns at once when it is open or on the migration's own flow.
    /// </summary>
    /// <exception cref="DatabaseMigrationException">The migration failed.</exception>
    /// <exception cref="InvalidOperationException">Called from another context's migration.</exception>
    public void Wait()
    {
        if (_bypass.Value)
            return;

        var gate = Open(wired: true);
        if (gate.IsCompletedSuccessfully)
            return;

        ThrowIfInsideAnotherMigration();

        try
        {
            gate.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            throw new DatabaseMigrationException(typeof(TContext), ex);
        }
    }

    /// <summary>
    /// Waits until the gate is open. Completes at once when it is open or on the migration's own flow.
    /// </summary>
    /// <exception cref="DatabaseMigrationException">The migration failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled first.</exception>
    /// <exception cref="InvalidOperationException">Called from another context's migration.</exception>
    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        if (_bypass.Value)
            return;

        var gate = Open(wired: true);
        if (gate.IsCompletedSuccessfully)
            return;

        ThrowIfInsideAnotherMigration();

        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && !gate.IsCompleted)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new DatabaseMigrationException(typeof(TContext), ex);
        }
    }

    /// <summary>
    /// Cancels a running gated migration and waits (up to <paramref name="cancellationToken"/>) for it to end.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancelMigration();

        var gate = _gate;
        if (gate is null || gate.IsCompleted)
            return;

        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The migration logged its own failure; the host is stopping either way.
        }
    }

    public void Dispose() => CancelMigration();

    /// <summary>
    /// Migrations run one at a time: this context's migration is queued behind the one the current flow runs, so
    /// waiting for it here would never end.
    /// </summary>
    private static void ThrowIfInsideAnotherMigration()
    {
        if (MigrationQueue.Current is { } migrating)
        {
            throw new InvalidOperationException(
                $"The migration of {migrating.Name} uses {typeof(TContext).Name}, whose own migration has not been " +
                "applied yet. Startup migrations run one at a time, so the migration would wait forever. A migration " +
                "must not use another context.");
        }
    }

    private (bool AutoMigrate, MigrationMode Mode) ReadSettings()
    {
        if (_services.GetService<MigrationRegistration<TContext>>() is null)
            return (false, MigrationMode.Gated);

        var global = _services.GetService<IOptionsMonitor<DatabaseMigrationOptions>>()?.CurrentValue;
        var context = _services.GetService<IOptionsMonitor<MigrationOptions>>()?.Get(OptionsName);

        // Per context (explicit) > global > built-in default.
        return (
            context?.ExplicitAutoMigrate ?? global?.AutoMigrate ?? true,
            context?.Mode ?? global?.Mode ?? MigrationMode.Gated);
    }

    private MigrationPlan Decide(bool autoMigrate, MigrationMode mode, bool wired)
    {
        if (!autoMigrate)
            return MigrationPlan.None;

        // Design-time tools (dotnet ef, Package Manager Console) build the application without starting it and then
        // manage the schema themselves. A database use of theirs must not apply every pending migration first:
        // "migrations remove" or "database update <older migration>" would act on a schema they did not ask for.
        if (EF.IsDesignTime)
            return MigrationPlan.None;

        switch (mode)
        {
            case MigrationMode.Gated when wired:
                return MigrationPlan.Gated;

            case MigrationMode.Gated:
                Logger?.LogWarning(
                    "MigrationMode.Gated needs the migration gate in the options of {Context} (AddDbContextSqlServer, " +
                    "or options.AddMigrationGate<{Context}>(serviceProvider)). Its migrations block startup instead " +
                    "(MigrationMode.Blocking).",
                    typeof(TContext).Name,
                    typeof(TContext).Name);
                return MigrationPlan.Blocking;

            case MigrationMode.Blocking:
                return MigrationPlan.Blocking;

            case MigrationMode.Background:
                return MigrationPlan.Background;

            default:
                throw new InvalidOperationException($"Unknown migration mode {mode} for {typeof(TContext).Name}.");
        }
    }

    /// <summary>
    /// Whether the options the application builds for <typeparamref name="TContext"/> contain this gate's interceptor.
    /// </summary>
    private bool IsWired()
    {
        using var scope = _services.CreateScope();
        var interceptors = scope.ServiceProvider.GetService<DbContextOptions<TContext>>()
            ?.FindExtension<CoreOptionsExtension>()
            ?.Interceptors;

        return interceptors?.Any(i => i is MigrationGateInterceptor<TContext> interceptor && ReferenceEquals(interceptor.Gate, this)) == true;
    }

    // Called under _sync.
    private Task StartMigration()
    {
        var runner = _services.GetRequiredService<MigrationRunner<TContext>>();
        var lifetime = _services.GetService<IHostApplicationLifetime>();

        lifetime?.ApplicationStopping.Register(static state => ((MigrationGate<TContext>)state!).CancelMigration(), this);

        // Take the place in the migration queue now, so that migrations run in the order they were started. Cancelled
        // (and never run) when the application stops first.
        var turn = MigrationQueue.WaitTurnAsync(_stopping.Token);

        // The migration belongs to the application, not to the caller that happened to start it: do not let it inherit
        // that caller's execution context.
        if (ExecutionContext.IsFlowSuppressed())
            return Task.Run(() => MigrateAsync(turn, runner, lifetime));

        using (ExecutionContext.SuppressFlow())
            return Task.Run(() => MigrateAsync(turn, runner, lifetime));
    }

    private async Task MigrateAsync(Task turn, MigrationRunner<TContext> runner, IHostApplicationLifetime? lifetime)
    {
        // This flow is the migrator: its own connections must not wait for the gate it is opening.
        _bypass.Value = true;

        try
        {
            // Wait for the migrations queued before this one, then run in this turn.
            await turn.ConfigureAwait(false);
            await MigrationQueue.RunTurnAsync(typeof(TContext), () => runner.RunAsync(Logger, _stopping.Token)).ConfigureAwait(false);
        }
        catch (Exception) when (!_stopping.IsCancellationRequested)
        {
            // The migrator has logged the cause. Never let the application run against the old schema.
            Logger?.LogCritical("Stopping the application because the migration of {Context} failed.", typeof(TContext).Name);
            lifetime?.StopApplication();
            throw;
        }
    }

    private void CancelMigration()
    {
        try
        {
            _stopping.Cancel();
        }
        catch (AggregateException)
        {
            // A callback of the migration's token threw; the migration ends with that error.
        }
    }

    private ILogger? Logger => _logger ??= _services.GetService<ILoggerFactory>()?.CreateLogger<MigrationGate<TContext>>();
}
