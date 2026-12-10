using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// The <c>database-migrations</c> health check: Unhealthy while a gate is closed or faulted, Healthy when all are open;
/// present only in hosts that use health checks.
/// </summary>
public class MigrationHealthCheckTests
{
    private const string CheckName = "database-migrations";

    [Fact]
    public async Task Gated_IsUnhealthyWhileMigrating_ThenHealthy()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, hold, configure: s => s.AddHealthChecks());

        // Closed before the host starts too: the migration has not run yet.
        var pending = await CheckAsync(host);
        Assert.Equal(HealthStatus.Unhealthy, pending.Status);

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        var migrating = await CheckAsync(host);
        Assert.Equal(HealthStatus.Unhealthy, migrating.Status);
        Assert.Equal("Migration of MigratingDbContext in progress.", migrating.Description);
        Assert.Equal("Closed", migrating.Data[typeof(MigratingDbContext).FullName!]);
        Assert.Contains("ready", migrating.Tags);
        Assert.DoesNotContain("live", migrating.Tags);

        hold.Release();
        await CountItemsAsync(host).WaitAsync(TestTimeout);

        var migrated = await CheckAsync(host);
        Assert.Equal(HealthStatus.Healthy, migrated.Status);
        Assert.Equal("Open", migrated.Data[typeof(MigratingDbContext).FullName!]);
        await host.StopAsync();
    }

    [Fact]
    public async Task Gated_FailedMigration_IsUnhealthyWithTheCause()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<BrokenMigrationDbContext>(database, MigrationMode.Gated, configure: s => s.AddHealthChecks());

        await host.StartAsync().WaitAsync(TestTimeout);
        await Assert.ThrowsAsync<DatabaseMigrationException>(() => UseAsync<BrokenMigrationDbContext>(host).WaitAsync(TestTimeout));

        var entry = await CheckAsync(host);

        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.Equal("Migration of BrokenMigrationDbContext failed.", entry.Description);
        Assert.IsAssignableFrom<System.Data.Common.DbException>(entry.Exception);
        Assert.Equal("Faulted", entry.Data[typeof(BrokenMigrationDbContext).FullName!]);
        await host.StopAsync();
    }

    [Theory]
    [InlineData(MigrationMode.Blocking)]
    [InlineData(MigrationMode.Background)]
    public async Task NonGatedModes_AreHealthy(MigrationMode mode)
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(database, mode, configure: s => s.AddHealthChecks());

        Assert.Equal(HealthStatus.Healthy, (await CheckAsync(host)).Status);
    }

    [Fact]
    public async Task AutoMigrateFalse_IsHealthy()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(
            database,
            configure: s => s.AddHealthChecks().Services.ConfigureDatabaseMigrations(o => o.AutoMigrate = false));

        Assert.Equal(HealthStatus.Healthy, (await CheckAsync(host)).Status);
    }

    [Fact]
    public async Task OneCheck_CoversEveryContext()
    {
        using var itemsDatabase = new SqliteTestDatabase();
        using var othersDatabase = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddHealthChecks();
        // Migrations run one at a time in registration order: Others first, then Items (held).
        AddContext<OtherMigratingDbContext>(builder.Services, othersDatabase, MigrationMode.Gated);
        AddContext<MigratingDbContext>(builder.Services, itemsDatabase, MigrationMode.Gated, hold);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);
        await UseAsync<OtherMigratingDbContext>(host).WaitAsync(TestTimeout);

        // One context still migrating is enough to be Unhealthy.
        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        var entry = Assert.Single(report.Entries).Value;
        Assert.Equal(HealthStatus.Unhealthy, entry.Status);
        Assert.Equal("Closed", entry.Data[typeof(MigratingDbContext).FullName!]);
        Assert.Equal("Open", entry.Data[typeof(OtherMigratingDbContext).FullName!]);

        hold.Release();
        await CountItemsAsync(host).WaitAsync(TestTimeout);
        Assert.Equal(HealthStatus.Healthy, (await CheckAsync(host)).Status);
        await host.StopAsync();
    }

    [Fact]
    public async Task WithoutAddHealthChecks_NothingIsAdded()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated);

        await host.StartAsync().WaitAsync(TestTimeout);

        Assert.Null(host.Services.GetService<HealthCheckService>());
        await host.StopAsync();
    }

    [Fact]
    public async Task AHostCheckWithTheSameName_Wins()
    {
        using var database = new SqliteTestDatabase();
        using var host = Build<MigratingDbContext>(
            database,
            MigrationMode.Gated,
            configure: s => s.AddHealthChecks().AddCheck(CheckName, () => HealthCheckResult.Degraded("the host's own")));

        var registration = Assert.Single(
            host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations,
            r => r.Name == CheckName);
        Assert.Equal(HealthStatus.Degraded, (await registration.Factory(host.Services).CheckHealthAsync(null!)).Status);
    }

    private static async Task<HealthReportEntry> CheckAsync(IHost host)
    {
        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        return report.Entries[CheckName];
    }
}
