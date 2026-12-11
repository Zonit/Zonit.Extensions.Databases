using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Startup migrations in <see cref="MigrationMode.Blocking"/> and <see cref="MigrationMode.Background"/> (unchanged
/// since 1.1.3), the guard against concurrent runs, and consumer workarounds that migrate before startup.
/// </summary>
public class MigrationTests
{
    // === Blocking ===

    [Fact]
    public async Task Blocking_MigrationsCompleteBeforeAnyHostedServiceStarts()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);

        // The probe is registered before the migration service on purpose.
        using var host = Build<MigratingDbContext>(database, MigrationMode.Blocking, hold, probe);

        var start = host.StartAsync();
        await hold.Reached.WaitAsync(TestTimeout);

        // The migration is in progress: startup is not complete and no hosted service has started.
        Assert.False(start.IsCompleted);
        Assert.False(probe.Started);

        hold.Release();
        await start.WaitAsync(TestTimeout);

        Assert.Equal(new[] { CreateItemsMigration.Id }, probe.AppliedAtStart);
        await host.StopAsync();
    }

    [Fact]
    public async Task Blocking_FailedMigration_AbortsStartup()
    {
        using var database = new SqliteTestDatabase();
        var probe = new SchemaProbe(database);
        using var host = Build<BrokenMigrationDbContext>(database, MigrationMode.Blocking, probe: probe);

        await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync().WaitAsync(TestTimeout));

        Assert.False(probe.Started);
    }

    [Fact]
    public async Task Blocking_DatabaseUseBeforeTheMigration_DoesNotWait()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Blocking);

        // The gate is open in this mode: before the host starts, the table does not exist yet.
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        Assert.Empty(await database.GetAppliedMigrationsAsync());
    }

    // === Background ===

    [Fact]
    public async Task Background_StartupDoesNotWait_AndMigrationsAreAppliedAfterwards()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);
        using var host = Build<MigratingDbContext>(database, MigrationMode.Background, hold, probe);

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // Started while the migration is still held.
        Assert.True(probe.Started);
        Assert.Empty(await database.GetAppliedMigrationsAsync());

        hold.Release();
        await BackgroundMigrationService(host).ExecuteTask!.WaitAsync(TestTimeout);

        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        await host.StopAsync();
    }

    [Fact]
    public async Task Background_DatabaseUseDuringTheMigration_DoesNotWait()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        using var host = Build<MigratingDbContext>(database, MigrationMode.Background, hold);

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // Nothing waits for a background migration (by design: that is what Gated is for).
        Assert.True(GateInterceptor<MigratingDbContext>(host).ConnectionOpeningAsync(null!, null!, default).IsCompletedSuccessfully);

        hold.Release();
        await BackgroundMigrationService(host).ExecuteTask!.WaitAsync(TestTimeout);
        await host.StopAsync();
    }

    [Fact]
    public async Task Background_Stop_CancelsAndAwaitsAMigrationStillRunning()
    {
        using var database = new SqliteTestDatabase();
        var slow = new SlowToCancelInterceptor(CreateItemsMigration.Sql);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Background, slow);
        using var host = builder.Build();
        var migration = host.Services.GetRequiredService<Zonit.Extensions.Databases.Migrations.MigrationGate<MigratingDbContext>>();

        await host.StartAsync().WaitAsync(TestTimeout);
        await slow.Reached.WaitAsync(TestTimeout);

        // Stopped mid-migration: the host disposes the container next, so the migration has to be over by then.
        await host.StopAsync().WaitAsync(TestTimeout);

        Assert.True(migration.Start().IsCompleted);
        Assert.Empty(await database.GetAppliedMigrationsAsync());
    }

    /// <summary>
    /// Holds a command until it is cancelled, then takes a moment to give up, as a database round trip does.
    /// </summary>
    private sealed class SlowToCancelInterceptor(string marker) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(marker, StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None);
                    throw;
                }
            }

            return result;
        }
    }

    // === Guard against concurrent runs ===

    [Fact]
    public async Task ConcurrentStarts_OnTheSameDatabase_ApplyMigrationsOnce()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var logs = new LogCollector();
        using var first = Build<MigratingDbContext>(database, MigrationMode.Blocking, hold, logs: logs);
        using var second = Build<MigratingDbContext>(database, MigrationMode.Blocking, hold, logs: logs);

        // Hold the first host's migration mid-flight, then start the second one. Without a guard the second host
        // would see the migration as pending and run it too (EF Core would then wait for the first to finish).
        var firstStart = Task.Run(() => first.StartAsync());
        await hold.Reached.WaitAsync(TestTimeout);
        var secondStart = Task.Run(() => second.StartAsync());
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        Assert.False(secondStart.IsCompleted);
        hold.Release();
        await Task.WhenAll(firstStart, secondStart).WaitAsync(TestTimeout);

        Assert.Single(logs.MigrationRuns);
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        await Task.WhenAll(first.StopAsync(), second.StopAsync());
    }

    // === Consumer workaround that migrates before start (Stand's AddDatabaseMigrationsBeforeStart) ===

    [Fact]
    public async Task Background_MigrationEventHasTheDocumentedTypeName()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Background);

        // Consumers locate it by name (see MigrationsBeforeStartWorkaround); the name is documented in its remarks.
        var migration = Assert.Single(host.Services.GetServices<IHostedService>());
        Assert.Equal(MigrationsBeforeStartWorkaround.MigrationEventTypeName, migration.GetType().GetGenericTypeDefinition().FullName);
    }

    [Theory]
    [InlineData(MigrationMode.Gated)]
    [InlineData(MigrationMode.Blocking)]
    [InlineData(MigrationMode.Background)]
    public async Task MigrationsBeforeStartWorkaround_WithLibraryMigrations_AppliesOnce(MigrationMode mode)
    {
        using var database = new SqliteTestDatabase();
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(
            database,
            mode,
            logs: logs,
            configure: services => services.Insert(0, ServiceDescriptor.Singleton<IHostedService, MigrationsBeforeStartWorkaround>()));

        await host.StartAsync().WaitAsync(TestTimeout);

        if (mode == MigrationMode.Background)
            await BackgroundMigrationService(host).ExecuteTask!.WaitAsync(TestTimeout);

        if (mode == MigrationMode.Gated)
            Assert.Equal(0, await CountItemsAsync(host).WaitAsync(TestTimeout));

        var run = Assert.Single(logs.MigrationRuns);
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());

        // Only in Background does the workaround find MigrationEvent`1 and migrate first, as in 1.1.3. In Gated it finds
        // nothing and does not hold up startup; the gate keeps the application off the old schema instead.
        Assert.Equal(mode == MigrationMode.Background, run.EndsWith("before startup", StringComparison.Ordinal));
        await host.StopAsync();
    }

    [Fact]
    public async Task Gated_WithAHostedServiceThatUsesTheDatabaseAtStart_WaitsWithoutDeadlock()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(
            database,
            MigrationMode.Gated,
            hold,
            logs: logs,
            configure: services => services.AddSingleton<MigratingInitializer<MigratingDbContext>>()
                .Insert(0, ServiceDescriptor.Singleton<IHostedService>(sp => sp.GetRequiredService<MigratingInitializer<MigratingDbContext>>())));

        var start = Task.Run(() => host.StartAsync());
        await hold.Reached.WaitAsync(TestTimeout);
        await Task.Delay(TimeSpan.FromMilliseconds(300));

        // The initializer's StartAsync is waiting for the gate.
        Assert.False(start.IsCompleted);

        hold.Release();
        await start.WaitAsync(TestTimeout);

        Assert.Equal(0, host.Services.GetRequiredService<MigratingInitializer<MigratingDbContext>>().PendingAtStart);
        Assert.Single(logs.MigrationRuns);
        await host.StopAsync();
    }
}
