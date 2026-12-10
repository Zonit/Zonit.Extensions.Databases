using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Startup migrations: <see cref="MigrationOptions.UseBackgroundMigration"/> = false blocks startup until migrations
/// are applied, true runs them in the background, and one context type is never migrated twice concurrently.
/// </summary>
public class MigrationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // === Registration ===

    [Fact]
    public void UseBackgroundMigration_False_RegistersAHostedServiceThatIsNotABackgroundService()
    {
        var hosted = HostedServiceTypes(o => o.UseBackgroundMigration = false);

        var migration = Assert.Single(hosted);
        Assert.False(typeof(BackgroundService).IsAssignableFrom(migration));
        Assert.True(typeof(IHostedLifecycleService).IsAssignableFrom(migration));
    }

    [Fact]
    public void UseBackgroundMigration_True_RegistersTheBackgroundMigrationEvent()
    {
        var hosted = HostedServiceTypes(o => o.UseBackgroundMigration = true);

        var migration = Assert.Single(hosted);
        Assert.True(typeof(BackgroundService).IsAssignableFrom(migration));
        // Consumers locate it by name (see MigrationsBeforeStartWorkaround); keep the name stable.
        Assert.Equal(MigrationsBeforeStartWorkaround.MigrationEventTypeName, migration.GetGenericTypeDefinition().FullName);
    }

    [Fact]
    public void AutoMigrate_False_RegistersNoMigrationService()
    {
        Assert.Empty(HostedServiceTypes(o => o.AutoMigrate = false));
        Assert.Empty(HostedServiceTypes(o => { o.AutoMigrate = false; o.UseBackgroundMigration = false; }));
    }

    // === Blocking (UseBackgroundMigration = false) ===

    [Fact]
    public async Task Blocking_MigrationsCompleteBeforeAnyHostedServiceStarts()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);

        // The probe is registered before the migration service on purpose.
        using var host = BuildHost<MigratingDbContext>(database, useBackgroundMigration: false, hold, probe);

        var start = host.StartAsync();
        await hold.Reached.WaitAsync(Timeout);

        // The migration is in progress: startup is not complete and no hosted service has started.
        Assert.False(start.IsCompleted);
        Assert.False(probe.Started);

        hold.Release();
        await start.WaitAsync(Timeout);

        Assert.Equal(new[] { CreateItemsMigration.Id }, probe.AppliedAtStart);
        await host.StopAsync();
    }

    [Fact]
    public async Task Blocking_FailedMigration_AbortsStartup()
    {
        using var database = new SqliteTestDatabase();
        var probe = new SchemaProbe(database);
        using var host = BuildHost<BrokenMigrationDbContext>(database, useBackgroundMigration: false, probe: probe);

        await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync().WaitAsync(Timeout));

        Assert.False(probe.Started);
    }

    // === Background (UseBackgroundMigration = true, the default) ===

    [Fact]
    public async Task Background_StartupDoesNotWait_AndMigrationsAreAppliedAfterwards()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var probe = new SchemaProbe(database);
        using var host = BuildHost<MigratingDbContext>(database, useBackgroundMigration: true, hold, probe);

        await host.StartAsync().WaitAsync(Timeout);
        await hold.Reached.WaitAsync(Timeout);

        // Started while the migration is still held.
        Assert.True(probe.Started);
        Assert.Empty(await database.GetAppliedMigrationsAsync());

        hold.Release();
        await MigrationService(host).ExecuteTask!.WaitAsync(Timeout);

        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        await host.StopAsync();
    }

    // === Guard against concurrent runs ===

    [Fact]
    public async Task ConcurrentStarts_OnTheSameDatabase_ApplyMigrationsOnce()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        var logs = new LogCollector();
        using var first = BuildHost<MigratingDbContext>(database, useBackgroundMigration: false, hold, logs: logs);
        using var second = BuildHost<MigratingDbContext>(database, useBackgroundMigration: false, hold, logs: logs);

        // Hold the first host's migration mid-flight, then start the second one. Without a guard the second host
        // would see the migration as pending and run it too (EF Core would then wait for the first to finish).
        var firstStart = Task.Run(() => first.StartAsync());
        await hold.Reached.WaitAsync(Timeout);
        var secondStart = Task.Run(() => second.StartAsync());
        await Task.Delay(TimeSpan.FromMilliseconds(500));

        Assert.False(secondStart.IsCompleted);
        hold.Release();
        await Task.WhenAll(firstStart, secondStart).WaitAsync(Timeout);

        Assert.Single(logs.MigrationRuns);
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        await Task.WhenAll(first.StopAsync(), second.StopAsync());
    }

    // === Consumer workaround that migrates before start (Stand's AddDatabaseMigrationsBeforeStart) ===

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MigrationsBeforeStartWorkaround_WithLibraryMigrations_AppliesOnce(bool useBackgroundMigration)
    {
        using var database = new SqliteTestDatabase();
        var logs = new LogCollector();
        using var host = BuildHost<MigratingDbContext>(
            database,
            useBackgroundMigration,
            logs: logs,
            configure: services => services.Insert(0, ServiceDescriptor.Singleton<IHostedService, MigrationsBeforeStartWorkaround>()));

        await host.StartAsync().WaitAsync(Timeout);

        if (useBackgroundMigration)
            await MigrationService(host).ExecuteTask!.WaitAsync(Timeout);

        Assert.Single(logs.MigrationRuns);
        Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
        await host.StopAsync();
    }

    // === Helpers ===

    private static List<Type> HostedServiceTypes(Action<MigrationOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Server"] = "localhost",
                ["Database:Name"] = "example",
            })
            .Build());

        services.AddDbSqlServer<BlogDbContext>(configure);

        return services
            .Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType!)
            .ToList();
    }

    private static IHost BuildHost<TContext>(
        SqliteTestDatabase database,
        bool useBackgroundMigration,
        HoldingCommandInterceptor? hold = null,
        SchemaProbe? probe = null,
        LogCollector? logs = null,
        Action<IServiceCollection>? configure = null)
        where TContext : DbContext
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        if (logs is not null)
            builder.Logging.AddProvider(logs);

        if (probe is not null)
            builder.Services.AddSingleton<IHostedService>(probe);

        builder.Services.AddDbContextFactory<TContext>(o => database.Configure(o, hold));
        builder.Services.AddDbMigrationSqlServer<TContext>(useBackgroundMigration);

        configure?.Invoke(builder.Services);

        return builder.Build();
    }

    private static BackgroundService MigrationService(IHost host)
        => host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Single();
}
