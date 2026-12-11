using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.Migrations;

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
/// Registered by <c>AddDbMigration</c>: marks <typeparamref name="TContext"/> for startup migrations and
/// carries the migration routines, so that their dynamic-code requirement, and the trimming annotation the context
/// factory needs, stay on the registration method.
/// </summary>
internal sealed class MigrationRegistration<TContext>(
    Func<IServiceProvider, CancellationToken, Task<TContext>> createContext,
    Func<TContext, CancellationToken, Task<IReadOnlyList<string>>> getPendingMigrations,
    Func<TContext, CancellationToken, Task> migrate)
    where TContext : DbContext
{
    public Func<IServiceProvider, CancellationToken, Task<TContext>> CreateContext { get; } = createContext;

    public Func<TContext, CancellationToken, Task<IReadOnlyList<string>>> GetPendingMigrations { get; } = getPendingMigrations;

    public Func<TContext, CancellationToken, Task> Migrate { get; } = migrate;
}

/// <summary>
/// Runs the registered migration routines with the application's context factory. Constructed by the container, and
/// resolved only when the migration starts: resolving the factory earlier, from inside the context options, would be
/// circular.
/// </summary>
internal sealed class MigrationRunner<TContext>(IServiceProvider services, MigrationRegistration<TContext> registration)
    where TContext : DbContext
{
    public Task<TContext> CreateContextAsync(CancellationToken cancellationToken)
        => registration.CreateContext(services, cancellationToken);

    public Task<IReadOnlyList<string>> GetPendingMigrationsAsync(TContext context, CancellationToken cancellationToken)
        => registration.GetPendingMigrations(context, cancellationToken);

    public Task MigrateAsync(TContext context, CancellationToken cancellationToken)
        => registration.Migrate(context, cancellationToken);
}

/// <summary>
/// The startup migration of one context type, one per service provider, and the <see cref="MigrationMode.Gated"/> gate
/// that database uses wait on (through <see cref="MigrationGateInterceptor{TContext}"/>) until it has been applied.
/// </summary>
/// <remarks>
/// <para>
/// The settings are resolved once, at runtime. The migration starts once:
/// </para>
/// <list type="bullet">
/// <item><description>
/// <see cref="MigrationPlan.Gated"/> and <see cref="MigrationPlan.Blocking"/>: when the host starts
/// (<see cref="IHostedLifecycleService.StartingAsync"/> of the first migration service starts all of them, in
/// registration order). A gated context's first database use before that starts it too, so seeding in
/// <c>Program.cs</c> runs the migration and waits for it instead of hanging.
/// </description></item>
/// <item><description>
/// <see cref="MigrationPlan.Background"/>: when the host starts its services (<see cref="IHostedService.StartAsync"/>).
/// </description></item>
/// </list>
/// <para>
/// The migration runs on its own flow, which bypasses the gate (an <see cref="AsyncLocal{T}"/>): otherwise its own
/// connections would wait for it. It first checks for pending migrations, concurrently with the other contexts, then
/// applies them in its database's lane (<see cref="MigrationScheduler"/>). The gate opens as soon as its own migration
/// is done: at once after the check when nothing is pending.
/// </para>
/// <para>
/// A migration that uses another context of the same database whose gate is still closed fails at once: that context's
/// migration runs after it in the lane, so the wait would never end.
/// </para>
/// <para>
/// In every plan other than <see cref="MigrationPlan.Gated"/> the gate is open from the start. At design time
/// (<see cref="EF.IsDesignTime"/>: <c>dotnet ef</c>, Package Manager Console) the plan is
/// <see cref="MigrationPlan.None"/>: the tools manage the schema themselves.
/// </para>
/// <para>
/// Each migration is one span of <see cref="MigrationTelemetry.ActivitySource"/> and one measurement of
/// <see cref="MigrationTelemetry.DurationInstrument"/>; its messages are <see cref="MigrationLog"/>.
/// </para>
/// </remarks>
internal sealed class MigrationGate<TContext>(IServiceProvider services) : IMigrationGate, IDisposable
    where TContext : DbContext
{
    private static readonly string ContextName = typeof(TContext).Name;
    private static readonly string ContextFullName = typeof(TContext).FullName ?? ContextName;
    private static readonly string ActivityName = "migrate " + ContextName;

    private readonly Lock _sync = new();
    private readonly AsyncLocal<bool> _bypass = new();
    private readonly CancellationTokenSource _stopping = new();

    // What database uses wait for. Null until the gate is resolved as open (Task.CompletedTask) or the gated migration
    // has started (the migration). The gate is open once this task has completed successfully.
    private volatile Task? _gate;
    private Task? _migration;
    private MigrationPlan? _plan;
    private string? _database;
    private ILogger? _logger;
    private MigrationTelemetry? _telemetry;
    private TimeProvider? _timeProvider;

    // The options the application builds for TContext, read once (building them runs application code).
    private DbContextOptions<TContext>? _options;
    private volatile bool _optionsRead;

    /// <summary>
    /// The name of the per-context <see cref="ContextMigrationOptions"/>.
    /// </summary>
    public static string OptionsName { get; } = typeof(TContext).FullName ?? typeof(TContext).Name;

    /// <summary>
    /// Whether database uses may proceed without waiting. The interceptor's fast path.
    /// </summary>
    public bool IsOpen => _gate is { IsCompletedSuccessfully: true };

    public Type ContextType => typeof(TContext);

    /// <summary>
    /// The key of the database the context migrates (<see cref="DatabaseKey"/>), read from its options once.
    /// </summary>
    public string Database => _database ??= ReadDatabaseKey();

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
            ?? new OperationCanceledException($"The migration of {ContextName} was cancelled.");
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
    /// Starts the migration if it has not started yet, whatever the plan. Returns the migration: completed for
    /// <see cref="MigrationPlan.None"/>.
    /// </summary>
    public Task Start(bool? wired = null)
    {
        var migration = _migration;
        if (migration is not null)
            return migration;

        var plan = Resolve(wired);
        if (plan == MigrationPlan.None)
            return Task.CompletedTask;

        // Outside the lock, like Resolve: it builds the context options.
        var database = Database;

        lock (_sync)
        {
            if (_migration is null)
            {
                _migration = StartMigration(plan, database);
                if (plan == MigrationPlan.Gated)
                    _gate = _migration;
            }

            return _migration;
        }
    }

    /// <summary>
    /// The host is starting: starts the migration of a <see cref="MigrationPlan.Gated"/> or
    /// <see cref="MigrationPlan.Blocking"/> context. A <see cref="MigrationPlan.Background"/> context starts with its
    /// hosted service instead.
    /// </summary>
    public void StartWithHost()
    {
        if (Resolve() is MigrationPlan.Gated or MigrationPlan.Blocking)
            Start();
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

        return Resolve(wired) == MigrationPlan.Gated ? Start(wired) : _gate!;
    }

    /// <summary>
    /// Blocks until the gate is open. Returns at once when it is open or on the migration's own flow.
    /// </summary>
    /// <exception cref="DatabaseMigrationException">The migration failed.</exception>
    /// <exception cref="InvalidOperationException">Called from the migration of another context of the same database.</exception>
    public void Wait()
    {
        if (_bypass.Value)
            return;

        var gate = Open(wired: true);
        if (gate.IsCompletedSuccessfully)
            return;

        ThrowIfInsideAMigrationOfTheSameDatabase();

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
    /// <exception cref="InvalidOperationException">Called from the migration of another context of the same database.</exception>
    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        if (_bypass.Value)
            return;

        var gate = Open(wired: true);
        if (gate.IsCompletedSuccessfully)
            return;

        ThrowIfInsideAMigrationOfTheSameDatabase();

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
    /// Cancels a running migration and waits (up to <paramref name="cancellationToken"/>) for it to end.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        CancelMigration();

        var migration = _migration;
        if (migration is null || migration.IsCompleted)
            return;

        try
        {
            await migration.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The migration logged its own failure; the host is stopping either way.
        }
    }

    public void Dispose() => CancelMigration();

    /// <summary>
    /// Migrations of one database run one at a time: if the current flow applies a migration of this context's
    /// database, this context's migration runs after it, so waiting for it here would never end.
    /// </summary>
    private void ThrowIfInsideAMigrationOfTheSameDatabase()
    {
        if (MigrationScheduler.Current is { } migrating && migrating.Database == Database)
        {
            throw new InvalidOperationException(
                $"The migration of {migrating.Context.Name} uses {ContextName}, whose own migration has not " +
                "been applied yet. Migrations of one database run one at a time, so the migration would wait forever. " +
                "A migration must not use another context.");
        }
    }

    private (bool AutoMigrate, MigrationMode Mode) ReadSettings()
    {
        if (services.GetService<MigrationRegistration<TContext>>() is null)
            return (false, MigrationMode.Gated);

        var global = services.GetService<IOptionsMonitor<DatabaseMigrationOptions>>()?.CurrentValue;
        var context = services.GetService<IOptionsMonitor<ContextMigrationOptions>>()?.Get(OptionsName);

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
                MigrationLog.GateNotWired(Logger, ContextName);
                return MigrationPlan.Blocking;

            case MigrationMode.Blocking:
                return MigrationPlan.Blocking;

            case MigrationMode.Background:
                return MigrationPlan.Background;

            default:
                throw new InvalidOperationException($"Unknown migration mode {mode} for {ContextName}.");
        }
    }

    private DbContextOptions<TContext>? ReadOptions()
    {
        if (_optionsRead)
            return _options;

        using (var scope = services.CreateScope())
            _options = scope.ServiceProvider.GetService<DbContextOptions<TContext>>();

        _optionsRead = true;
        return _options;
    }

    /// <summary>
    /// Whether the options the application builds for <typeparamref name="TContext"/> contain this gate's interceptor.
    /// </summary>
    private bool IsWired()
        => ReadOptions()?.FindExtension<CoreOptionsExtension>()?.Interceptors
            ?.Any(i => i is MigrationGateInterceptor<TContext> interceptor && ReferenceEquals(interceptor.Gate, this)) == true;

    private string ReadDatabaseKey() => ReadOptions() is { } options ? DatabaseKey.Of(options) : string.Empty;

    // Called under _sync.
    private Task StartMigration(MigrationPlan plan, string database)
    {
        var runner = services.GetRequiredService<MigrationRunner<TContext>>();
        var lifetime = services.GetService<IHostApplicationLifetime>();

        lifetime?.ApplicationStopping.Register(static state => ((MigrationGate<TContext>)state!).CancelMigration(), this);

        // Take the place in the database's lane now, so that its migrations run in the order they were started.
        var ticket = MigrationScheduler.TakeTicket(database, typeof(TContext));

        // The migration belongs to the application, not to the caller that happened to start it: do not let it inherit
        // that caller's execution context.
        if (ExecutionContext.IsFlowSuppressed())
            return Task.Run(() => MigrateAsync(plan, database, ticket, runner, lifetime));

        using (ExecutionContext.SuppressFlow())
            return Task.Run(() => MigrateAsync(plan, database, ticket, runner, lifetime));
    }

    private async Task MigrateAsync(
        MigrationPlan plan,
        string database,
        MigrationTicket ticket,
        MigrationRunner<TContext> runner,
        IHostApplicationLifetime? lifetime)
    {
        // This flow is the migrator: its own connections must not wait for the gate it is opening.
        _bypass.Value = true;
        var cancellationToken = _stopping.Token;

        // Nothing is measured while nobody listens. The span has no parent: the flow does not inherit the caller's
        // execution context (see StartMigration).
        var telemetry = Telemetry;
        var started = telemetry.IsDurationEnabled ? TimeProvider.GetTimestamp() : (long?)null;
        using var activity = MigrationTelemetry.ActivitySource.StartActivity(ActivityName);
        activity?.SetTag(MigrationTelemetry.ContextTag, ContextFullName);

        var outcome = MigrationOutcome.Cancelled;
        var applied = 0;
        Exception? failure = null;

        try
        {
            await using var context = await runner.CreateContextAsync(cancellationToken).ConfigureAwait(false);

            // Phase 1, concurrently with the other contexts. Creates nothing.
            var pending = await CheckAsync(runner, context, limited: true, cancellationToken).ConfigureAwait(false);

            if (pending is not { Count: 0 })
            {
                // Phase 2, one at a time in this database.
                await ticket.WaitForTurnAsync(cancellationToken).ConfigureAwait(false);

                // Read again when the check failed, or when the same context of another host in the process may have
                // applied these migrations meanwhile. (MigrateAsync applies only what is missing anyway; this keeps
                // the log and the metrics right.)
                if (pending is null || ticket.Repeated)
                    pending = await CheckAsync(runner, context, limited: false, cancellationToken).ConfigureAwait(false);
            }

            if (pending is { Count: 0 })
            {
                outcome = MigrationOutcome.UpToDate;
                MigrationLog.UpToDate(Logger, ContextName);
                return;
            }

            MigrationScheduler.Current = new MigrationScope(typeof(TContext), database);

            if (pending is not null)
                MigrationLog.Applying(Logger, pending.Count, ContextName);
            else
                MigrationLog.ApplyingUncounted(Logger, ContextName);

            await runner.MigrateAsync(context, cancellationToken).ConfigureAwait(false);

            outcome = MigrationOutcome.Applied;
            applied = pending?.Count ?? 0;
            MigrationLog.Applied(Logger, ContextName);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            outcome = MigrationOutcome.Failed;
            failure = ex;
            MigrationLog.Failed(Logger, ex, ContextName);

            // Never let the application run against the old schema. Blocking aborts startup with the exception and
            // Background stops the host through the BackgroundService.
            if (plan == MigrationPlan.Gated)
            {
                MigrationLog.StoppingApplication(Logger, ContextName);
                lifetime?.StopApplication();
            }

            throw;
        }
        finally
        {
            ticket.Release();
            telemetry.Record(
                activity,
                ContextFullName,
                outcome,
                applied,
                failure,
                started is { } start ? TimeProvider.GetElapsedTime(start) : null);
        }
    }

    /// <summary>
    /// The pending migrations, or <see langword="null"/> when the check failed: the apply phase then decides, in the
    /// lane (another context of the same database may be creating it right now). <c>limited</c>: whether the check
    /// counts against <see cref="MigrationScheduler.MaxConcurrentChecks"/>.
    /// </summary>
    private async Task<IReadOnlyList<string>?> CheckAsync(
        MigrationRunner<TContext> runner,
        TContext context,
        bool limited,
        CancellationToken cancellationToken)
    {
        if (limited)
            await MigrationScheduler.EnterCheckAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await runner.GetPendingMigrationsAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            MigrationLog.CheckFailed(Logger, ex, ContextName);
            return null;
        }
        finally
        {
            if (limited)
                MigrationScheduler.ExitCheck();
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

    // Category: Zonit.Extensions.Databases.Migrations.MigrationGate, for every context.
    private ILogger Logger
        => _logger ??= (ILogger?)services.GetService<ILoggerFactory>()?.CreateLogger<MigrationGate<TContext>>() ?? NullLogger.Instance;

    private MigrationTelemetry Telemetry
        => _telemetry ??= services.GetService<MigrationTelemetry>() ?? new MigrationTelemetry(meterFactory: null);

    private TimeProvider TimeProvider => _timeProvider ??= services.GetService<TimeProvider>() ?? TimeProvider.System;
}
