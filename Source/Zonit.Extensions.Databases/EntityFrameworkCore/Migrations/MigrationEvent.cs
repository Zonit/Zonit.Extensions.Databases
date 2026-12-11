using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.CodeAnalysis;
namespace Zonit.Extensions.Databases.Migrations;

/// <summary>
/// Hosted service that applies pending migrations in the background (<see cref="MigrationMode.Background"/>).
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// <para>
/// The host does not wait for it: other hosted services start, and an ASP.NET Core app may serve requests, while the
/// migration is still running. If the migration fails the exception is logged and, with the default
/// <c>BackgroundServiceExceptionBehavior.StopHost</c>, the host stops. On stop, a migration still running is
/// cancelled and awaited, as in the other modes, so the container is not disposed under it.
/// </para>
/// <para>
/// The migration starts in <see cref="StartAsync"/>, which takes its place in its database's lane
/// (<see cref="MigrationScheduler"/>) while the host starts its services in registration order.
/// </para>
/// <para>
/// Code that locates this type by name to migrate before startup finds it as
/// <c>Zonit.Extensions.Databases.Migrations.MigrationEvent`1</c> (until 11.0.0-preview.3 it was in the
/// <c>Zonit.Extensions.Databases.SqlServer.Backgrounds</c> namespace, also for PostgreSQL). It is used only in
/// <see cref="MigrationMode.Background"/>; <see cref="MigrationMode.Gated"/> makes such code unnecessary.
/// </para>
/// <para>
/// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
/// </para>
/// </remarks>
internal sealed class MigrationEvent<TContext>(MigrationGate<TContext> gate) : BackgroundService
    where TContext : DbContext
{
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Start here rather than in ExecuteAsync: BackgroundService may run ExecuteAsync on the thread pool (it does
        // from .NET 10), which would leave the order of the lane to chance.
        gate.Start();
        return base.StartAsync(cancellationToken);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => gate.Start().WaitAsync(stoppingToken);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // The base stops waiting for the migration; the migration itself runs until the gate cancels it.
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        await gate.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Hosted service that applies pending migrations before the host starts any hosted service
/// (<see cref="MigrationMode.Blocking"/>).
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
/// <remarks>
/// <para>
/// The migration runs in <see cref="IHostedLifecycleService.StartingAsync"/>. The host completes <c>StartingAsync</c> of
/// every lifecycle service before it calls <see cref="IHostedService.StartAsync"/> on any hosted service, whatever the
/// registration order. The ASP.NET Core server starts in its <c>StartAsync</c>, so no request is served before the
/// migrations are applied. If the migration fails, host startup is aborted with that exception.
/// </para>
/// <para>
/// The first <c>StartingAsync</c> starts every gated and blocking migration (<see cref="MigrationStartup"/>), and each
/// waits only for its own. So startup waits for the slowest database, not for the sum of all migrations, and a context
/// with nothing pending costs one check.
/// </para>
/// <para>
/// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
/// </para>
/// </remarks>
internal sealed class BlockingMigrationEvent<TContext>(MigrationGate<TContext> gate, IServiceProvider services) : IHostedLifecycleService
    where TContext : DbContext
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        MigrationStartup.StartAll(services);
        return gate.Start().WaitAsync(cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => gate.StopAsync(cancellationToken);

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
/// unless a database use started it earlier. The first <c>StartingAsync</c> starts every gated and blocking migration
/// (<see cref="MigrationStartup"/>). Startup does not wait. On stop, a migration still running is cancelled and awaited.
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
internal sealed class GatedMigrationEvent<TContext>(MigrationGate<TContext> gate, IServiceProvider services) : IHostedLifecycleService
    where TContext : DbContext
{
    public Task StartingAsync(CancellationToken cancellationToken)
    {
        MigrationStartup.StartAll(services);
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => gate.StopAsync(cancellationToken);

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Starts the gated and blocking migrations of every context when the host starts.
/// </summary>
internal static class MigrationStartup
{
    /// <summary>
    /// Starts every gated and blocking migration that has not started yet, in registration order. Idempotent: each
    /// migration service calls it from its <c>StartingAsync</c>, and the first call does the work.
    /// </summary>
    public static void StartAll(IServiceProvider services)
    {
        foreach (var gate in services.GetServices<IMigrationGate>())
            gate.StartWithHost();
    }
}

/// <summary>
/// The migration routines of <typeparamref name="TContext"/>, run by the <see cref="MigrationGate{TContext}"/>.
/// </summary>
/// <typeparam name="TContext">The DbContext type to migrate.</typeparam>
[RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
internal static class DatabaseMigrator<TContext>
    where TContext : DbContext
{
    /// <summary>
    /// The migrations not applied yet. All of them when the database does not exist; creates nothing.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GetPendingMigrationsAsync(TContext context, CancellationToken cancellationToken)
        => [.. await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)];

    /// <summary>
    /// Creates the database if needed and applies the pending migrations. Idempotent.
    /// </summary>
    public static Task MigrateAsync(TContext context, CancellationToken cancellationToken)
        => context.Database.MigrateAsync(cancellationToken);
}
