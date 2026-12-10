using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Zonit.Extensions.Databases.SqlServer.Migrations;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Startup migrations: pending checks of all contexts run concurrently; migrations of one database run one at a time
/// in registration order, migrations of different databases in parallel.
/// </summary>
public class MigrationSchedulerTests
{
    private static readonly TimeSpan StillWaiting = TimeSpan.FromMilliseconds(300);

    private static readonly Type[] RegistrationOrder =
        [typeof(MigratingDbContext), typeof(OtherMigratingDbContext), typeof(ThirdMigratingDbContext)];

    [Theory]
    [InlineData(MigrationMode.Gated)]
    [InlineData(MigrationMode.Background)]
    [InlineData(MigrationMode.Blocking)]
    public async Task ContextsSharingOneDatabase_ApplyOneAtATime_InRegistrationOrder(MigrationMode mode)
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
        var recorder = new MigrationCommandRecorder();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Gated, recorder);
        AddContext<OtherMigratingDbContext>(builder.Services, database, MigrationMode.Gated, recorder);
        AddContext<ThirdMigratingDbContext>(builder.Services, database, MigrationMode.Gated, recorder);
        using var host = builder.Build();

        Assert.False(database.Exists);

        // A use before the host starts starts its context's migration first; the host start starts the others.
        Assert.Equal(0, await CountAsync<ThirdMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Thirds").WaitAsync(TestTimeout));
        await host.StartAsync().WaitAsync(TestTimeout);

        var counts = await Task.WhenAll(
            CountAsync<MigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Items"),
            CountAsync<OtherMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Others"),
            CountAsync<ThirdMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Thirds")).WaitAsync(TestTimeout);

        Assert.Equal(new[] { 0, 0, 0 }, counts);
        Assert.Equal(3, (await database.GetAppliedMigrationsAsync()).Count);

        // One context created the database and the others migrated after it, never at the same time.
        Assert.Equal(1, recorder.MaxConcurrentMigrations());
        await host.StopAsync();
    }

    [Fact]
    public async Task UpToDateContext_OpensWithoutWaitingForAnotherContextsMigration()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);
        await MigrateDirectlyAsync<OtherMigratingDbContext>(database);

        // Items is first in the database's lane and held; Others, after it, has nothing pending.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Gated, hold);
        AddContext<OtherMigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        var items = Task.Run(() => CountItemsAsync(host));
        await UseAsync<OtherMigratingDbContext>(host).WaitAsync(TestTimeout);
        Assert.False(items.IsCompleted);

        hold.Release();
        Assert.Equal(0, await items.WaitAsync(TestTimeout));
        await host.StopAsync();
    }

    [Fact]
    public async Task Gated_TwoDatabases_MigrateInParallel_AndEachDatabaseOneAtATime()
    {
        using var firstDatabase = new SqliteTestDatabase();
        using var secondDatabase = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        // First database: Items (held), then Thirds. Second database: Others.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, firstDatabase, MigrationMode.Gated, hold);
        AddContext<ThirdMigratingDbContext>(builder.Services, firstDatabase, MigrationMode.Gated);
        AddContext<OtherMigratingDbContext>(builder.Services, secondDatabase, MigrationMode.Gated);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // While Items is being migrated, Others is migrated in the other database; Thirds waits for Items.
        var thirds = Task.Run(() => UseAsync<ThirdMigratingDbContext>(host));
        await UseAsync<OtherMigratingDbContext>(host).WaitAsync(TestTimeout);
        Assert.Equal([CreateOthersMigration.Id], await secondDatabase.GetAppliedMigrationsAsync());
        await Task.Delay(StillWaiting);
        Assert.False(thirds.IsCompleted);

        hold.Release();
        await thirds.WaitAsync(TestTimeout);
        Assert.Equal(0, await CountItemsAsync(host).WaitAsync(TestTimeout));
        await host.StopAsync();
    }

    [Fact]
    public async Task Blocking_DoesNotWaitForAnotherDatabaseOneByOne()
    {
        using var firstDatabase = new SqliteTestDatabase();
        using var secondDatabase = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, firstDatabase, MigrationMode.Blocking, hold);
        AddContext<OtherMigratingDbContext>(builder.Services, secondDatabase, MigrationMode.Blocking);
        using var host = builder.Build();

        // Startup waits for both, but the second database is migrated while the first is still held.
        var start = host.StartAsync();
        await hold.Reached.WaitAsync(TestTimeout);
        await WaitUntilAsync(async () => (await secondDatabase.GetAppliedMigrationsAsync()).Count == 1);
        Assert.False(start.IsCompleted);

        hold.Release();
        await start.WaitAsync(TestTimeout);
        await host.StopAsync();
    }

    [Fact]
    public async Task MigrationThatUsesAContextOfTheSameDatabase_FailsInsteadOfWaitingForever()
    {
        using var database = new SqliteTestDatabase();
        var useOthers = new CallbackCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Gated, useOthers);
        AddContext<OtherMigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        using var host = builder.Build();
        useOthers.Callback = () => UseAsync<OtherMigratingDbContext>(host);

        await host.StartAsync().WaitAsync(TestTimeout);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        var cause = Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(
            "The migration of MigratingDbContext uses OtherMigratingDbContext, whose own migration has not been applied " +
            "yet. Migrations of one database run one at a time, so the migration would wait forever. A migration must " +
            "not use another context.",
            cause.Message);
        Assert.True(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
        await host.StopAsync().WaitAsync(TestTimeout);
    }

    [Fact]
    public async Task MigrationThatUsesAContextOfAnotherDatabase_WaitsForItsMigration()
    {
        using var itemsDatabase = new SqliteTestDatabase();
        using var othersDatabase = new SqliteTestDatabase();
        var useOthers = new CallbackCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, itemsDatabase, MigrationMode.Gated, useOthers);
        AddContext<OtherMigratingDbContext>(builder.Services, othersDatabase, MigrationMode.Gated);
        using var host = builder.Build();
        useOthers.Callback = () => CountAsync<OtherMigratingDbContext>(host, "SELECT COUNT(*) AS Value FROM Others");

        await host.StartAsync().WaitAsync(TestTimeout);

        Assert.Equal(0, await CountItemsAsync(host).WaitAsync(TestTimeout));
        await host.StopAsync();
    }

    [Fact]
    public async Task HostStop_CancelsTheMigrationsWaitingInTheLane_WithoutHanging()
    {
        using var database = new SqliteTestDatabase();
        using var hold = new HoldingCommandInterceptor(CreateItemsMigration.Sql);

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        AddContext<MigratingDbContext>(builder.Services, database, MigrationMode.Gated, hold);
        AddContext<OtherMigratingDbContext>(builder.Services, database, MigrationMode.Gated);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(TestTimeout);
        await hold.Reached.WaitAsync(TestTimeout);

        // Items is migrating (held) and Others waits for it in the same database. Stopping cancels both.
        var others = Task.Run(() => UseAsync<OtherMigratingDbContext>(host));
        await Task.Delay(StillWaiting);
        Assert.False(others.IsCompleted);
        await host.StopAsync().WaitAsync(TestTimeout);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() => others.WaitAsync(TestTimeout));
        Assert.IsAssignableFrom<OperationCanceledException>(exception.InnerException);
        await Assert.ThrowsAsync<DatabaseMigrationException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
        Assert.DoesNotContain(CreateOthersMigration.Id, await database.GetAppliedMigrationsAsync());
    }

    [Theory]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Database=Shop;Integrated Security=True", @"Data Source=(LocalDB)\mssqllocaldb;Initial Catalog=SHOP;Trusted_Connection=True")]
    [InlineData("Server=.;Database=Shop", "Server=localhost;Database=shop")]
    [InlineData("Server=(local);Database=Shop", "Server=tcp:127.0.0.1,1433;Database=Shop")]
    [InlineData(@"Server=.\SQLEXPRESS;Database=Shop", @"Server=localhost\sqlexpress;Database=Shop;User ID=app;Password=x")]
    [InlineData("Server=db.example.com,1433;Database=Shop", "Server=tcp:DB.example.com;Database=Shop;Encrypt=True")]
    [InlineData(@"Data Source=""(localdb)\MSSQLLocalDB"";Initial Catalog='Shop'", @"Server=(localdb)\mssqllocaldb;Database=shop")]
    [InlineData(" server = . ; database = Shop ; ", "Server=localhost;Database=Shop")]
    [InlineData(@"Server=.;Password=""a;b=c"";Database=Shop", "Server=.;Database=Shop")]
    [InlineData("Address=db1;Initial Catalog=Shop", "Server=db1;Database=Shop")]
    [InlineData("Data Source=a.db;Cache=Shared", "Data Source=A.db")]
    public void DatabaseKey_SameDatabase_SameKey(string first, string second)
        => Assert.Equal(DatabaseKey.FromConnectionString(first), DatabaseKey.FromConnectionString(second));

    [Theory]
    [InlineData("Server=.;Database=Shop", "Server=.;Database=Blog")]
    [InlineData(@"Server=(localdb)\MSSQLLocalDB;Database=Shop", @"Server=(localdb)\Other;Database=Shop")]
    [InlineData("Server=db1;Database=Shop", "Server=db2;Database=Shop")]
    [InlineData("Server=db1,1433;Database=Shop", "Server=db1,1444;Database=Shop")]
    [InlineData("Data Source=a.db", "Data Source=b.db;Cache=Shared")]
    [InlineData("Server=.;Database=Shop;Database=Blog", "Server=.;Database=Shop")]
    [InlineData(@"Server=.;Database=""Shop", "Server=.;Database=Shop")]
    public void DatabaseKey_DifferentDatabases_DifferentKeys(string first, string second)
        => Assert.NotEqual(DatabaseKey.FromConnectionString(first), DatabaseKey.FromConnectionString(second));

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

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TestTimeout);
        while (!await condition())
            await Task.Delay(20, timeout.Token);
    }

    private static async Task MigrateDirectlyAsync<TContext>(SqliteTestDatabase database) where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        database.Configure(options);
        await using var context = (TContext)Activator.CreateInstance(typeof(TContext), options.Options)!;
        await context.Database.MigrateAsync();
    }

    private static async Task<int> CountAsync<TContext>(IHost host, string sql) where TContext : DbContext
    {
        await using var context = await host.Services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync();
        return await context.Database.SqlQueryRaw<int>(sql).SingleAsync();
    }
}
