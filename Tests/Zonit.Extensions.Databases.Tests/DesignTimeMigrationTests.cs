using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.Tests.Infrastructure;
using static Zonit.Extensions.Databases.Tests.Infrastructure.MigrationHosts;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Runs alone: <see cref="EF.IsDesignTime"/> is process-wide.
/// </summary>
[CollectionDefinition(nameof(DesignTimeCollection), DisableParallelization = true)]
public class DesignTimeCollection;

/// <summary>
/// At design time (<c>dotnet ef</c>) the gate is open and database use does not trigger the startup migration.
/// </summary>
[Collection(nameof(DesignTimeCollection))]
public class DesignTimeMigrationTests
{
    [Fact]
    public async Task AtDesignTime_DatabaseUseDoesNotMigrate_AndTheToolManagesTheSchema()
    {
        using var database = new SqliteTestDatabase();
        var logs = new LogCollector();

        // What dotnet ef does: build the host (never started) and resolve the context from it.
        using var host = Build<MigratingDbContext>(database, MigrationMode.Gated, logs: logs);

        EF.IsDesignTime = true;
        try
        {
            // A query of the tool's (e.g. "migrations remove" reading the history) reaches the database as it is.
            await Assert.ThrowsAnyAsync<DbException>(() => CountItemsAsync(host).WaitAsync(TestTimeout));
            Assert.Empty(await database.GetAppliedMigrationsAsync());

            // "database update": the tool migrates, without waiting for a gate.
            await using var context = await host.Services.GetRequiredService<IDbContextFactory<MigratingDbContext>>().CreateDbContextAsync();
            await context.Database.MigrateAsync().WaitAsync(TestTimeout);

            Assert.Equal(new[] { CreateItemsMigration.Id }, await database.GetAppliedMigrationsAsync());
            Assert.Empty(logs.MigrationRuns);
        }
        finally
        {
            EF.IsDesignTime = false;
        }
    }
}
