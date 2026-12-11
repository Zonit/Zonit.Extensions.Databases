using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// 11.0: <c>UpdateRangeAsync</c> writes only what the action changed. Up to 1.1.x it marked every column of every
/// selected row modified, which overwrote concurrent changes to other columns and counted unchanged rows.
/// </summary>
public sealed class UpdateRangeChangeTrackingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly List<string> _commands = [];

    public UpdateRangeChangeTrackingTests()
    {
        _connection.Open();

        using var db = CreateFactory().CreateDbContext();
        db.Database.EnsureCreated();
        db.Counters.AddRange(new Counter { Name = "a" }, new Counter { Name = "b" }, new Counter { Name = "c" });
        db.SaveChanges();
        _commands.Clear();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task UpdateRange_WritesOnlyTheChangedColumn()
    {
        var repository = new CounterRepository(CreateFactory());

        var updated = await repository.AsQuery().UpdateRangeAsync(c => c.Hits++);

        Assert.Equal(3, updated);
        var updates = Updates();
        Assert.Equal(3, updates.Count);
        Assert.All(updates, sql =>
        {
            Assert.Contains("\"Hits\"", sql);
            Assert.DoesNotContain("\"Name\" =", sql);
        });
    }

    [Fact]
    public async Task UpdateRange_CountsOnlyTheRowsTheActionChanged()
    {
        var repository = new CounterRepository(CreateFactory());

        var updated = await repository.AsQuery().UpdateRangeAsync(c =>
        {
            if (c.Name == "b")
                c.Hits = 7;
        });

        Assert.Equal(1, updated);
        Assert.Single(Updates());
        Assert.Equal([0, 7, 0], await HitsAsync());
    }

    [Fact]
    public async Task UpdateRange_ActionChangesNothing_WritesNothing()
    {
        var repository = new CounterRepository(CreateFactory());

        var updated = await repository.AsQuery().UpdateRangeAsync(c => c.Hits = c.Hits);

        Assert.Equal(0, updated);
        Assert.Empty(Updates());
    }

    [Fact]
    public async Task UpdateRange_KeepsAConcurrentChangeToAnotherColumn()
    {
        var factory = CreateFactory();
        var repository = new CounterRepository(factory);

        await repository.Where(c => c.Name == "a").UpdateRangeAsync(c =>
        {
            // Another writer renames the row after it was loaded and before this update is saved.
            using var other = factory.CreateDbContext();
            other.Counters.Where(x => x.Id == c.Id).ExecuteUpdate(s => s.SetProperty(x => x.Name, "renamed"));

            c.Hits = 5;
        });

        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Counters.SingleAsync(c => c.Hits == 5);
        Assert.Equal("renamed", row.Name);
    }

    [Fact]
    public async Task UpdateRange_ContextDefaultsToNoTracking_StillUpdates()
    {
        var repository = new CounterRepository(CreateFactory(QueryTrackingBehavior.NoTracking));

        var updated = await repository.Where(c => c.Name != "c").UpdateRangeAsync(c => c.Hits = 3);

        Assert.Equal(2, updated);
        Assert.Equal([3, 3, 0], await HitsAsync());
    }

    private IDbContextFactory<CounterContext> CreateFactory(QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll)
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<CounterContext>(options => options
            .UseSqlite(_connection)
            .UseQueryTrackingBehavior(tracking)
            .AddInterceptors(new CommandCapture(_commands)));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<CounterContext>>();
    }

    private List<string> Updates()
        => _commands.Where(sql => sql.TrimStart().StartsWith("UPDATE \"Counters\"", StringComparison.Ordinal)).ToList();

    private async Task<List<int>> HitsAsync()
    {
        await using var db = await CreateFactory().CreateDbContextAsync();
        return await db.Counters.OrderBy(c => c.Name).Select(c => c.Hits).ToListAsync();
    }

    public sealed class Counter
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Hits { get; set; }
    }

    public sealed class CounterContext(DbContextOptions<CounterContext> options) : DbContext(options)
    {
        public DbSet<Counter> Counters => Set<Counter>();
    }

    private sealed class CounterRepository(IDbContextFactory<CounterContext> factory)
        : SqlServerRepository<Counter, CounterContext>(factory, null!);

    /// <summary>
    /// Records the text of every command EF Core runs (SQLite runs an UPDATE as a reader: <c>RETURNING 1</c>).
    /// </summary>
    private sealed class CommandCapture(List<string> commands) : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command)
        {
            lock (commands)
            {
                commands.Add(command.CommandText);
            }
        }
    }
}
