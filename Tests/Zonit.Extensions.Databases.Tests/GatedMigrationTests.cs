using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <see cref="MigrationMode.Gated"/>: the host starts at once, and every database use of a context waits until that
/// context's migration has been applied.
/// </summary>
public class GatedMigrationTests
{
    private static readonly TimeSpan StillWaiting = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task StartupDoesNotWait_QueriesWaitForTheMigration_ThenSeeTheNewSchema()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, hold, probe, logs);

        // Startup completes while the migration (started by the host) is held.
        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);
        Assert.True(probe.Started);

        var asyncQuery = Task.Run(() => CountItemsAsync(host));
        var syncQuery = Task.Run(() => CountItems(host));
        await Task.Delay(StillWaiting);

        Assert.False(asyncQuery.IsCompleted);
        Assert.False(syncQuery.IsCompleted);

        // The migrator's own connections go through the same gate; releasing it must not deadlock.
        hold.Release();

        Assert.Equal(0, await asyncQuery.WaitAsync(TestTimeout));
        Assert.Equal(0, await syncQuery.WaitAsync(TestTimeout));
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        Assert.Single(logs.MigrationRuns);
        await host.StopAsync();
    }

    [Fact]
    public async Task Interceptor_WaitsWhileClosed_AndOnceOpenCompletesSynchronouslyWithoutAllocating()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, hold);
        var interceptor = GateInterceptor<MigratingDbContext>(host);

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        var closed = interceptor.ConnectionOpeningAsync(null!, null!, default).AsTask();
        await Task.Delay(StillWaiting);
        Assert.False(closed.IsCompleted);

        hold.Release();
        await closed.WaitAsync(TestTimeout);

        // Open: a completed ValueTask, no await, no allocation; the synchronous path returns at once too.
        _ = interceptor.ConnectionOpeningAsync(null!, null!, default);
        interceptor.ConnectionOpening(null!, null!, default);

        var completed = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            if (interceptor.ConnectionOpeningAsync(null!, null!, default).IsCompletedSuccessfully)
                completed++;

            interceptor.ConnectionOpening(null!, null!, default);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(1000, completed);
        Assert.Equal(0, allocated);
        await host.StopAsync();
    }

    [Fact]
    public async Task DatabaseUseBeforeTheHostStarts_RunsTheMigrationAndDoesNotHang()
    {
        using var database = new SqliteTestDatabase();
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, logs: logs);

        // Seeding in Program.cs before app.Run(): the first use starts the migration and waits for it.
        Assert.Equal(0, await CountItemsAsync(host).WaitAsync(TestTimeout));
        Assert.Equal(0, await Task.Run(() => CountItems(host)).WaitAsync(TestTimeout));

        // Starting the host afterwards does not migrate again.
        await host.StartAsync().WaitAsync(TestTimeout);
        await host.StopAsync();

        Assert.Single(logs.MigrationRuns);
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
    }

    [Fact]
    public async Task ConcurrentFirstUses_StartTheMigrationOnce()
    {
        using var database = new SqliteTestDatabase();
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, logs: logs);

        var uses = Enumerable.Range(0, 8)
            .Select(i => i % 2 == 0 ? Task.Run(() => CountItemsAsync(host)) : Task.Run(() => CountItems(host)))
            .ToList();

        Assert.All(await Task.WhenAll(uses).WaitAsync(TestTimeout), count => Assert.Equal(0, count));
        Assert.Single(logs.MigrationRuns);
    }

    [Fact]
    public async Task EachContextOpens_WhenItsOwnMigrationIsApplied()
    {
        using var othersDatabase = new SqliteTestDatabase();
        using var itemsDatabase = new SqliteTestDatabase();
        using var thirdsDatabase = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        // Migrations run one at a time in registration order: Others, Items (held), then Thirds.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<OtherMigratingDbContext>(builder.Services, othersDatabase, MigrationMode.Gated);
        AddContext<MigratingDbContext>(builder.Services, itemsDatabase, MigrationMode.Gated, hold);
        AddContext<ThirdMigratingDbContext>(builder.Services, thirdsDatabase, MigrationMode.Gated);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // Others is migrated and usable while Items is still migrating and Thirds is queued behind it.
        var items = Task.Run(() => CountItemsAsync(host));
        var thirds = Task.Run(() => UseAsync<ThirdMigratingDbContext>(host));
        await UseAsync<OtherMigratingDbContext>(host).WaitAsync(TestTimeout);
        await Task.Delay(StillWaiting);
        Assert.False(items.IsCompleted);
        Assert.False(thirds.IsCompleted);

        hold.Release();
        Assert.Equal(0, await items.WaitAsync(TestTimeout));
        await thirds.WaitAsync(TestTimeout);
        await host.StopAsync();
    }

    [Fact]
    public async Task CancelledWait_ThrowsForTheCaller_AndLeavesTheMigrationRunning()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, hold);

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        using var cancellation = new CancellationTokenSource(StillWaiting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CountItemsAsync(host, cancellation.Token));

        hold.Release();
        Assert.Equal(0, await CountItemsAsync(host).WaitAsync(TestTimeout));
        await host.StopAsync();
    }

    // === Failure ===

    [Fact]
    public async Task FailedMigration_FailsEveryUseWithAClearException_AndStopsTheApplication()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor("THIS IS NOT SQL");
        using var host = Build<BrokenMigrationDbContext>(database, MigrationMode.Gated, hold);
        var stopping = new TaskCompletionSource();
        host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() => stopping.TrySetResult());

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        var waiting = Task.Run(() => UseAsync<BrokenMigrationDbContext>(host));
        await Task.Delay(StillWaiting);
        Assert.False(waiting.IsCompleted);
        Assert.False(stopping.Task.IsCompleted);

        hold.Release();

        AssertMigrationFailure(await Assert.ThrowsAsync<DatabaseMigrationException>(() => waiting.WaitAsync(TestTimeout)));
        await stopping.Task.WaitAsync(TestTimeout);

        // Later uses, asynchronous and synchronous, fail the same way.
        AssertMigrationFailure(await Assert.ThrowsAsync<DatabaseMigrationException>(() => UseAsync<BrokenMigrationDbContext>(host)));
        AssertMigrationFailure(Assert.Throws<DatabaseMigrationException>(() =>
        {
            using var context = host.Services.GetRequiredService<IDbContextFactory<BrokenMigrationDbContext>>().CreateDbContext();
            context.Database.ExecuteSqlRaw("SELECT 1");
        }));

        await host.StopAsync();
    }

    [Fact]
    public async Task FailedMigration_BeforeTheHostStarts_FailsTheUse()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<BrokenMigrationDbContext>(database, MigrationMode.Gated);

        AssertMigrationFailure(await Assert.ThrowsAsync<DatabaseMigrationException>(() => UseAsync<BrokenMigrationDbContext>(host).WaitAsync(TestTimeout)));
    }

    private static void AssertMigrationFailure(DatabaseMigrationException exception)
    {
        Assert.Equal("Migration of BrokenMigrationDbContext failed.", exception.Message);
        Assert.Equal(typeof(BrokenMigrationDbContext), exception.ContextType);
        Assert.IsAssignableFrom<DbException>(exception.InnerException);
    }

    // === Settings that turn the gate off ===

    [Fact]
    public async Task WithoutTheGateInTheOptions_FallsBackToBlocking()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);
        var logs = new LogCollector();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, hold, probe, logs, gate: false);

        var start = host.StartAsync();
        await hold.Reached.WaitAsync(TestTimeout);

        // Nothing could hold database uses back, so startup waits instead: the app never sees the old schema.
        Assert.False(start.IsCompleted);
        Assert.False(probe.Started);

        hold.Release();
        await start.WaitAsync(TestTimeout);

        Assert.Equal(new[] { CreateItemsMigration.Id }, probe.AppliedAtStart);
        Assert.Contains(logs.Messages, m => m.Message.Contains("MigrationMode.Gated needs the migration gate", StringComparison.Ordinal));
        await host.StopAsync();
    }

    [Fact]
    public async Task AutoMigrateFalse_OpensTheGate_AndMigratesNothing()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(
            database,
            configure: services => services.ConfigureDatabaseMigrations(o => o.AutoMigrate = false));

        await host.StartAsync().WaitAsync(TestTimeout);

        // No waiting: the query reaches the database, which has no Items table.
        await Assert.ThrowsAnyAsync<DbException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        Assert.Empty(await database.GetAppliedMigrationsAsync());
        await host.StopAsync();
    }
}
