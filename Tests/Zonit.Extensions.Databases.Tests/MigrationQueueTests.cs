using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Startup migrations run one at a time in the process, across all context types, in registration order. Contexts
/// that share one (possibly not yet existing) database must not migrate it concurrently.
/// </summary>
public class MigrationQueueTests
{
    private static readonly TimeSpan StillWaiting = TimeSpan.FromMilliseconds(300);

    private static readonly Type[] RegistrationOrder =
        [typeof(MigratingDbContext), typeof(OtherMigratingDbContext), typeof(ThirdMigratingDbContext)];

    [Theory]
    [InlineData(MigrationMode.Gated)]
    [InlineData(MigrationMode.Background)]
    [InlineData(MigrationMode.Blocking)]
    public async Task ContextsSharingOneDatabase_MigrateOneAtATime_InRegistrationOrder(MigrationMode mode)
    {
        using var database = new SqliteTestDatabase();
        var recorder = new MigrationCommandRecorder();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, mode, recorder);
        AddContext<OtherMigratingDbContext>(builder.Services, database, mode, recorder);
        AddContext<ThirdMigratingDbContext>(builder.Services, database, mode, recorder);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await WaitForMigrationsAsync(host, mode);

        Assert.Equal(1, recorder.MaxConcurrentMigrations());
        Assert.Equal(RegistrationOrder, recorder.MigrationOrder());
        Assert.Equal(
            new[] { CreateItemsMigration.Id, CreateOthersMigration.Id, CreateThirdsMigration.Id }.Order(),
            (await database.GetAppliedMigrationsAsync()).Order());
        await host.StopAsync();
    }

    [Fact]
    public async Task Gated_SeveralContextsOnADatabaseThatDoesNotExistYet_AllMigrate()
    {
        using var database = new SqliteTestDatabase();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        AddContext<OtherMigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        AddContext<ThirdMigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        using var host = builder.Build();

        Assert.False(database.Exists);

        // A use before the host starts queues its context's migration first; the host start queues the others.
        Assert.Equal(0, await CountAsync<ThirdMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Thirds").WaitAsync(TestTimeout));
        await host.StartAsync().WaitAsync(TestTimeout);

        var counts = await Task.WhenAll(
            CountAsync<MigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Items"),
            CountAsync<OtherMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Others"),
            CountAsync<ThirdMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Thirds")).WaitAsync(TestTimeout);

        Assert.Equal(new[] { 0, 0, 0 }, counts);
        Assert.Equal(3, (await database.GetAppliedMigrationsAsync()).Count);
        await host.StopAsync();
    }

    [Fact]
    public async Task MigrationThatUsesAContextQueuedBehindIt_FailsInsteadOfWaitingForever()
    {
        using var itemsDatabase = new SqliteTestDatabase();
        using var othersDatabase = new SqliteTestDatabase();
        var useOthers = new CallbackCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, itemsDatabase, MigrationMode.Gated, useOthers);
        AddContext<OtherMigratingDbContext>(builder.Services, othersDatabase, MigrationMode.Gated);
        using var host = builder.Build();
        useOthers.Callback = () => UseAsync<OtherMigratingDbContext>(host);

        await host.StartAsync().WaitAsync(TestTimeout);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        var cause = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(
            "The migration of MigratingDbContext uses OtherMigratingDbContext, whose own migration has not been applied " +
            "yet. Startup migrations run one at a time, so the migration would wait forever. A migration must not use " +
            "another context.",
            cause.Message);
        Assert.True(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
        await host.StopAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task HostStop_CancelsTheQueuedMigrations_WithoutHanging()
    {
        using var itemsDatabase = new SqliteTestDatabase();
        using var othersDatabase = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, itemsDatabase, MigrationMode.Gated, hold);
        AddContext<OtherMigratingDbContext>(builder.Services, othersDatabase, MigrationMode.Gated);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // Items is migrating (held) and Others is queued behind it. Stopping cancels both.
        var others = Task.Run(() => UseAsync<OtherMigratingDbContext>(host));
        await Task.Delay(StillWaiting);
        Assert.False(others.IsCompleted);
        await host.StopAsync().WaitAsync(TestTimeout);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() => others.WaitAsync(TestTimeout));
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
        await Assert.ThrowsAsync<DatabaseMigrationException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        Assert.Empty(await othersDatabase.GetAppliedMigrationsAsync());
    }

    private static async Task WaitForMigrationsAsync(IHost host, MigrationMode mode)
    {
        switch (mode)
        {
            case MigrationMode.Gated:
                await Task.WhenAll(
                    ProbeAsync<MigratingDbContext>(host),
                    ProbeAsync<OtherMigratingDbContext>(host),
                    ProbeAsync<ThirdMigratingDbContext>(host)).WaitAsync(TestTimeout);
                break;

            case MigrationMode.Background:
                await Task.WhenAll(host.Services.GetServices<IHostedService>()
                    .OfType<BackgroundService>()
                    .Select(service => service.ExecuteTask!)).WaitAsync(TestTimeout);
                break;

            // Blocking: StartAsync returned after the migrations.
        }
    }

    private static async Task<int> CountAsync<TContext>(IHost host, string sql) where TContext : DbContext
    {
        await using var context = await host.Services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync();
        return await context.Database.SqlQueryRaw<int>(sql).SingleAsync();
    }
}
