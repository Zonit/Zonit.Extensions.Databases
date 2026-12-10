using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.SqlServer.Migrations;

namespace Zonit.Extensions.Databases.SqlServer.Backgrounds;

/// <summary>
/// Hosted service that applies pending migrations in the background (<see cref="MigrationMode.Background"/>).
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// <para>
/// The host does not wait for it: other hosted services start, and an ASP.NET Core app may serve requests, while the
/// migration is still running. If the migration fails the exception is logged and, with the default
/// <see cref="BackgroundServiceExceptionBehavior.StopHost"/>, the host stops.
/// </para>
/// <para>
/// The migration waits for its turn in the <see cref="MigrationQueue"/>. It takes its place there when the host starts
/// it, so contexts migrate in registration order.
/// </para>
/// <para>
/// Consumers locate this type by name (<c>Zonit.Extensions.Databases.SqlServer.Backgrounds.MigrationEvent`1</c>) to
/// migrate before startup; keep the name. It is used only in <see cref="MigrationMode.Background"/>.
/// </para>
/// <para>
/// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
/// </para>
/// </remarks>
[RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
internal sealed class MigrationEvent<TContext> : BackgroundService
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contextFactory;
    private readonly ILogger<MigrationEvent<TContext>>? _logger;
    private readonly CancellationTokenSource _stopping = new();
    private Task? _turn;

    public MigrationEvent(
        IDbContextFactory<TContext> contextFactory,
        ILogger<MigrationEvent<TContext>>? logger = null)
    {
        _contextFactory = contextFactory;
        _logger = logger;
    }

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Take the place in the migration queue now, while the host starts its services in registration order.
        // BackgroundService may run ExecuteAsync on the thread pool (it does from .NET 10), which would leave the order
        // to chance.
        _turn = MigrationQueue.WaitTurnAsync(_stopping.Token);
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var turn = _turn ?? MigrationQueue.WaitTurnAsync(_stopping.Token);

        // Stopping the host cancels the wait for the turn too: a migration still queued then never runs.
        using var stopping = stoppingToken.Register(static state => ((CancellationTokenSource)state!).Cancel(), _stopping);

        await turn.ConfigureAwait(false);
        await MigrationQueue.RunTurnAsync(
            typeof(TContext),
            () => DatabaseMigrator<TContext>.ApplyAsync(_contextFactory, _logger, stoppingToken)).ConfigureAwait(false);
    }
}

/// <summary>
/// Hosted service that applies pending migrations before the host starts any hosted service
/// (<see cref="MigrationMode.Blocking"/>).
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// <para>
/// Migrations run in <see cref="IHostedLifecycleService.StartingAsync"/>. The host completes <c>StartingAsync</c> of
/// every lifecycle service before it calls <see cref="IHostedService.StartAsync"/> on any hosted service, whatever the
/// registration order. The ASP.NET Core server starts in its <c>StartAsync</c>, so no request is served before the
/// migrations are applied. If the migration fails, host startup is aborted with that exception.
/// </para>
/// <para>
/// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
/// </para>
/// </remarks>
[RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
internal sealed class BlockingMigrationEvent<TContext> : IHostedLifecycleService
    where TContext : DbContext
{
    private readonly IDbContextFactory<TContext> _contextFactory;
    private readonly ILogger<BlockingMigrationEvent<TContext>>? _logger;

    public BlockingMigrationEvent(
        IDbContextFactory<TContext> contextFactory,
        ILogger<BlockingMigrationEvent<TContext>>? logger = null)
    {
        _contextFactory = contextFactory;
        _logger = logger;
    }

    public Task StartingAsync(CancellationToken cancellationToken)
        => DatabaseMigrator<TContext>.MigrateAsync(_contextFactory, _logger, cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Hosted service of <see cref="MigrationMode.Gated"/>: starts the migration when the host starts, without waiting for
/// it. Database uses of the context wait for it through the <see cref="MigrationGate{TContext}"/>.
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// <para>
/// The migration starts in <see cref="IHostedLifecycleService.StartingAsync"/>, before any hosted service starts,
/// unless a database use started it earlier. Startup does not wait. On stop, a migration still running is cancelled
/// and awaited.
/// </para>
/// <para>
/// It is also the (idle) hosted service of a context whose <c>AutoMigrate</c> resolves to <see langword="false"/>: its
/// gate is open and it does nothing.
/// </para>
/// <para>
/// Its name differs from <see cref="MigrationEvent{TContext}"/> on purpose: a consumer workaround that finds contexts
/// by that name and migrates them before startup (for example Stand's <c>AddDatabaseMigrationsBeforeStart</c>) finds
/// nothing in this mode and does not hold up startup.
/// </para>
/// </remarks>
internal sealed class GatedMigrationEvent<TContext>(MigrationGate<TContext> gate) : IHostedLifecycleService
    where TContext : DbContext
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        gate.Open();
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => gate.StopAsync(cancellationToken);

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Applies pending migrations of <typeparamref name="TContext"/>.
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// Migrations run one at a time in the process, across every context type and host, through the
/// <see cref="MigrationQueue"/>. Contexts that share one database never migrate it concurrently, and neither do two
/// registrations of the same context or hosts started side by side. A run that waited reads the pending migrations again
/// and finds nothing left to do. A failed run is not remembered, so the next one tries again.
/// </remarks>
[RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
internal static class DatabaseMigrator<TContext>
    where TContext : DbContext
{
    /// <summary>
    /// Queues the migration, waits for its turn and applies the pending migrations. Used by
    /// <see cref="MigrationMode.Blocking"/>.
    /// </summary>
    public static Task MigrateAsync(
        IDbContextFactory<TContext> contextFactory,
        ILogger? logger,
        CancellationToken cancellationToken)
        => MigrationQueue.RunAsync(
            typeof(TContext),
            token => ApplyAsync(contextFactory, logger, token),
            cancellationToken);

    /// <summary>
    /// Applies the pending migrations. The caller holds the <see cref="MigrationQueue"/> turn.
    /// </summary>
    public static async Task ApplyAsync(
        IDbContextFactory<TContext> contextFactory,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();

            if (pending.Count == 0)
                return;

            logger?.LogInformation(
                "Applying {Count} pending migrations for {Context}...",
                pending.Count,
                typeof(TContext).Name);

            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

            logger?.LogInformation(
                "Successfully applied migrations for {Context}",
                typeof(TContext).Name);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to migrate database for {Context}", typeof(TContext).Name);
            throw;
        }
    }
}
