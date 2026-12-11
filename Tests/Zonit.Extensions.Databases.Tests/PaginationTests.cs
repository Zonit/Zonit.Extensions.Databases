using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>ToPageAsync</c> and <c>ToLastPageAsync</c> (#21) on SQLite: one <c>COUNT</c> and one page query, pages numbered
/// from the start of the ordering, the primary key as the last ordering, pages near the end read from the end.
/// </summary>
public sealed class PaginationTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly CommandLog _log = new();
    private readonly ServiceProvider _services;
    private readonly IDatabaseRepository<Entry> _entries;

    /// <summary>
    /// 25 entries, <c>e01</c> to <c>e25</c> (ids 1 to 25), in groups of 4 (<c>Group = (Id - 1) / 4</c>); the first
    /// three have two remarks each.
    /// </summary>
    public PaginationTests()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContextFactory<PageContext>(options => options.UseSqlite(_connection).AddInterceptors(_log));
        _services = services.BuildServiceProvider();
        var factory = _services.GetRequiredService<IDbContextFactory<PageContext>>();

        using (var db = factory.CreateDbContext())
        {
            db.Database.EnsureCreated();
            db.Entries.AddRange(Enumerable.Range(1, 25).Select(i => new Entry
            {
                Id = i,
                Name = $"e{i:00}",
                Group = (i - 1) / 4,
                Remarks = i <= 3 ? [new Remark { Text = $"r{i}a" }, new Remark { Text = $"r{i}b" }] : [],
            }));
            db.Tags.AddRange(Enumerable.Range(1, 5).Select(i => new Tag { EntryId = i, Name = $"t{i}" }));
            db.SaveChanges();

            // A keyless entity is not created by EnsureCreated: it maps to a view.
            db.Database.ExecuteSqlRaw("CREATE TABLE \"Readings\" (\"Sensor\" TEXT NOT NULL, \"Value\" INTEGER NOT NULL)");
            for (var i = 1; i <= 5; i++)
                db.Database.ExecuteSql($"INSERT INTO \"Readings\" (\"Sensor\", \"Value\") VALUES ({$"s{i}"}, {i})");
        }

        _entries = new Repository<Entry>(factory, _services);
        _log.Clear();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    // === Numbering ===

    [Fact]
    public async Task Pages_AreNumberedFromTheStart_AndOnlyTheLastIsShort()
    {
        var first = await _entries.OrderBy(e => e.Name).ToPageAsync(1, 10);
        var second = await _entries.OrderBy(e => e.Name).ToPageAsync(2, 10);
        var third = await _entries.OrderBy(e => e.Name).ToPageAsync(3, 10);

        Assert.Equal(Names(1, 10), first.Items.Select(e => e.Name));
        Assert.Equal(Names(11, 20), second.Items.Select(e => e.Name));
        Assert.Equal(Names(21, 25), third.Items.Select(e => e.Name));

        Assert.Equal((1, 10, 25, 3, false, true), Shape(first));
        Assert.Equal((2, 10, 25, 3, true, true), Shape(second));
        Assert.Equal((3, 10, 25, 3, true, false), Shape(third));
    }

    [Fact]
    public async Task LastPage_IsTheLastNumberedPage_WithOneCountAndOnePageQuery()
    {
        var last = await _entries.OrderBy(e => e.Name).ToLastPageAsync(10);

        Assert.Equal(Names(21, 25), last.Items.Select(e => e.Name));
        Assert.Equal((3, 10, 25, 3, true, false), Shape(last));
        Assert.Equal(2, _log.Commands.Count);
        Assert.Contains("COUNT(*)", _log.Commands[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task PastTheEnd_IsEmpty_WithTheCounts_AndOnlyTheCountQuery()
    {
        var page = await _entries.OrderBy(e => e.Name).ToPageAsync(9, 10);

        Assert.Empty(page.Items);
        Assert.Equal((9, 10, 25, 3, true, false), Shape(page));
        Assert.Single(_log.Commands);
    }

    [Fact]
    public async Task NoRows_PageOneAndTheLastPage_AreEmptyPageOne()
    {
        var none = _entries.Where(e => e.Name == "missing").OrderBy(e => e.Name);

        Assert.Equal((1, 5, 0, 0, false, false), Shape(await none.ToPageAsync(1, 5)));
        Assert.Equal((1, 5, 0, 0, false, false), Shape(await none.ToLastPageAsync(5)));
        Assert.Empty((await none.ToLastPageAsync(5)).Items);
    }

    [Theory]
    [InlineData(0, 10, "pageNumber")]
    [InlineData(-1, 10, "pageNumber")]
    [InlineData(1, 0, "pageSize")]
    public async Task InvalidNumberOrSize_Throws(int number, int size, string parameter)
    {
        var error = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _entries.OrderBy(e => e.Name).ToPageAsync(number, size));

        Assert.Equal(parameter, error.ParamName);
        Assert.Empty(_log.Commands);
    }

    [Fact]
    public async Task InvalidSize_OnTheLastPage_Throws()
        => Assert.Equal("pageSize", (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _entries.OrderBy(e => e.Name).ToLastPageAsync(0))).ParamName);

    // === Ordering ===

    [Fact]
    public async Task EqualOrderingKeys_EveryRowOnExactlyOnePage_ForwardAndFromTheEnd()
    {
        // Ordered by Group only, rows tie four at a time; the key decides within a group, on every page.
        var pages = new List<Page<Entry>>();
        for (var number = 1; number <= 5; number++)
            pages.Add(await _entries.OrderByDescending(e => e.Group).ToPageAsync(number, 6));

        var expected = Enumerable.Range(1, 25).OrderByDescending(i => (i - 1) / 4).ThenBy(i => i).ToList();
        Assert.Equal(expected, pages.SelectMany(p => p.Items).Select(e => e.Id));
        Assert.Equal(expected[^1..], (await _entries.OrderByDescending(e => e.Group).ToLastPageAsync(6)).Items.Select(e => e.Id));
    }

    [Fact]
    public async Task APageNearTheEnd_IsReadInReverseFromTheEnd()
    {
        await _entries.OrderBy(e => e.Name).ToPageAsync(1, 10);
        Assert.Contains("ORDER BY \"e\".\"Name\", \"e\".\"Id\"", _log.Commands[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", _log.Commands[^1], StringComparison.Ordinal);

        // Page 2 of 3 is rows 11-20: five rows after it, ten before it.
        var second = await _entries.OrderBy(e => e.Name).ToPageAsync(2, 10);
        Assert.Contains("ORDER BY \"e\".\"Name\" DESC, \"e\".\"Id\" DESC", _log.Commands[^1], StringComparison.Ordinal);
        Assert.Contains("OFFSET", _log.Commands[^1], StringComparison.Ordinal);
        Assert.Equal(Names(11, 20), second.Items.Select(e => e.Name));

        // Page 3 of 3 is the end: nothing to skip.
        await _entries.OrderBy(e => e.Name).ToPageAsync(3, 10);
        Assert.Contains("ORDER BY \"e\".\"Name\" DESC, \"e\".\"Id\" DESC", _log.Commands[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", _log.Commands[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrderingByTheKey_IsNotRepeated()
    {
        var page = await _entries.OrderByDescending(e => e.Id).ToPageAsync(1, 3);

        Assert.Equal([25, 24, 23], page.Items.Select(e => e.Id));
        Assert.Contains("ORDER BY \"e\".\"Id\" DESC", _log.Commands[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("\"Id\" DESC, \"e\".\"Id\"", _log.Commands[^1], StringComparison.Ordinal);
    }

    // === With the rest of the query ===

    [Fact]
    public async Task Where_AndSoftDelete_DecideTheRowsAndTheCount()
    {
        await using (var db = await _services.GetRequiredService<IDbContextFactory<PageContext>>().CreateDbContextAsync())
        {
            await db.Entries.Where(e => e.Id == 2 || e.Id == 4).ExecuteUpdateAsync(s => s.SetProperty(e => e.DeletedAt, DateTimeOffset.UtcNow));
        }

        var page = await _entries.Where(e => e.Id <= 10).OrderBy(e => e.Id).ToPageAsync(2, 3);
        Assert.Equal([6, 7, 8], page.Items.Select(e => e.Id));
        Assert.Equal(8, page.TotalCount);

        var withDeleted = await _entries.AsQuery().WithDeleted().Where(e => e.Id <= 10).OrderBy(e => e.Id).ToPageAsync(2, 3);
        Assert.Equal([4, 5, 6], withDeleted.Items.Select(e => e.Id));
        Assert.Equal(10, withDeleted.TotalCount);
    }

    [Fact]
    public async Task Include_LoadsTheWholeCollectionsOfThePage()
    {
        var page = await _entries.Include(e => e.Remarks).OrderBy(e => e.Id).ToPageAsync(1, 2);

        Assert.Equal([["r1a", "r1b"], ["r2a", "r2b"]], page.Items.Select(e => e.Remarks.Select(r => r.Text).Order().ToArray()));
        Assert.Equal(25, page.TotalCount);
    }

    [Fact]
    public async Task Selector_ProjectsThePageInTheDatabase()
    {
        var page = await _entries.OrderBy(e => e.Name).ToPageAsync(e => new { e.Name, Remarks = e.Remarks.Count }, 1, 4);
        var last = await _entries.OrderBy(e => e.Name).ToLastPageAsync(e => e.Name, 4);

        Assert.Equal([("e01", 2), ("e02", 2), ("e03", 2), ("e04", 0)], page.Items.Select(x => (x.Name, x.Remarks)));
        Assert.Equal(["e25"], last.Items);
        Assert.Equal((7, 4, 25, 7, true, false), Shape(last));
    }

    [Fact]
    public async Task Dto_IsMappedWithTheMappingService()
    {
        var services = new ServiceCollection().AddSingleton<IMappingService, NameMappingService>().BuildServiceProvider();
        var entries = new Repository<Entry>(_services.GetRequiredService<IDbContextFactory<PageContext>>(), services);

        var page = await entries.OrderBy(e => e.Name).ToPageAsync<string>(2, 10);
        var last = await entries.OrderBy(e => e.Name).ToLastPageAsync<string>(10);

        Assert.Equal(Names(11, 20), page.Items);
        Assert.Equal(Names(21, 25), last.Items);
        Assert.Equal((3, 10, 25, 3, true, false), Shape(last));
    }

    // === Keys first ===

    [Fact]
    public async Task APageThatSkipsRows_IsReadKeysFirst_WithTheOrderingRepeatedOutside()
    {
        await _entries.OrderBy(e => e.Name).ToPageAsync(1, 6);
        Assert.DoesNotContain(" IN (", _log.Commands[^1], StringComparison.Ordinal);

        // Page 2 of 5 skips 6 rows from the start: the subquery selects the page's keys, the outer query its rows.
        var second = await _entries.OrderBy(e => e.Name).ToPageAsync(2, 6);
        var sql = OneLine(_log.Commands[^1]);

        Assert.Equal(Names(7, 12), second.Items.Select(e => e.Name));
        Assert.Contains(
            "\"e\".\"Id\" IN ( SELECT \"e0\".\"Id\" FROM \"Entries\" AS \"e0\" WHERE \"e0\".\"DeletedAt\" IS NULL "
            + "ORDER BY \"e0\".\"Name\", \"e0\".\"Id\" LIMIT @Take OFFSET @Skip )",
            sql,
            StringComparison.Ordinal);
        Assert.EndsWith(") ORDER BY \"e\".\"Name\", \"e\".\"Id\"", sql, StringComparison.Ordinal);

        // Page 4 of 5 is read from the end, keys first too.
        var fourth = await _entries.OrderBy(e => e.Name).ToPageAsync(4, 6);
        Assert.Equal(Names(19, 24), fourth.Items.Select(e => e.Name));
        Assert.Contains(" IN (", _log.Commands[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeysFirstPages_SendOneStatement_WhateverTheSkipAndTake()
    {
        // Skip 3 Take 3, then Skip 6 Take 3: equal values must not change the statement.
        await _entries.OrderBy(e => e.Name).ToPageAsync(2, 3);
        var second = _log.Commands[^1];
        await _entries.OrderBy(e => e.Name).ToPageAsync(3, 3);

        Assert.Equal(second, _log.Commands[^1]);
    }

    [Fact]
    public async Task KeysFirst_KeepsTheIncludes_TheProjection_AndTheSoftDeleteBehavior()
    {
        // Rows 21-24 by Name descending: e05, e04, e03, e02, read from the end skipping e01.
        var included = await _entries.Include(e => e.Remarks).OrderByDescending(e => e.Name).ToPageAsync(6, 4);
        Assert.Equal([0, 0, 2, 2], included.Items.Select(e => e.Remarks.Count));
        Assert.Contains(" IN (", _log.Commands[^1], StringComparison.Ordinal);

        var projected = await _entries.OrderByDescending(e => e.Name).ToPageAsync(e => new { e.Name, Remarks = e.Remarks.Count }, 6, 4);
        Assert.Equal([("e05", 0), ("e04", 0), ("e03", 2), ("e02", 2)], projected.Items.Select(x => (x.Name, x.Remarks)));

        await using (var db = await _services.GetRequiredService<IDbContextFactory<PageContext>>().CreateDbContextAsync())
        {
            await db.Entries.Where(e => e.Id == 2 || e.Id == 4 || e.Id == 9).ExecuteUpdateAsync(s => s.SetProperty(e => e.DeletedAt, DateTimeOffset.UtcNow));
        }

        var deleted = await _entries.AsQuery().OnlyDeleted().OrderBy(e => e.Id).ToPageAsync(2, 1);
        Assert.Equal([4], deleted.Items.Select(e => e.Id));
        Assert.Contains(" IN (", _log.Commands[^1], StringComparison.Ordinal);

        var withDeleted = await _entries.AsQuery().WithDeleted().Where(e => e.Id <= 10).OrderBy(e => e.Id).ToPageAsync(2, 4);
        Assert.Equal([5, 6, 7, 8], withDeleted.Items.Select(e => e.Id));
    }

    [Fact]
    public async Task CompositeKeys_AndKeylessEntities_SkipWithOffset()
    {
        var factory = _services.GetRequiredService<IDbContextFactory<PageContext>>();

        var tags = await new Repository<Tag>(factory, _services).OrderBy(t => t.Name).ToPageAsync(2, 2);
        Assert.Equal(["t3", "t4"], tags.Items.Select(t => t.Name));
        Assert.DoesNotContain(" IN (", _log.Commands[^1], StringComparison.Ordinal);
        Assert.Contains("OFFSET", _log.Commands[^1], StringComparison.Ordinal);

        var readings = await new Repository<Reading>(factory, _services).OrderBy(r => r.Value).ToPageAsync(2, 2);
        Assert.Equal([3, 4], readings.Items.Select(r => r.Value));
        Assert.DoesNotContain(" IN (", _log.Commands[^1], StringComparison.Ordinal);
        Assert.Contains("OFFSET", _log.Commands[^1], StringComparison.Ordinal);
    }

    // === Page<T> ===

    [Fact]
    public void Page_CountsPages_AndChecksItsArguments()
    {
        Assert.Equal(0, new Page<int>([], 1, 10, 0).PageCount);
        Assert.Equal(1, new Page<int>([1], 1, 10, 10).PageCount);
        Assert.Equal(2, new Page<int>([1], 2, 10, 11).PageCount);
        Assert.Equal(int.MaxValue, new Page<int>([], 1, 1, int.MaxValue).PageCount);
        Assert.Equal(1, new Page<int>([], 1, int.MaxValue, int.MaxValue).PageCount);

        Assert.Throws<ArgumentNullException>(() => new Page<int>(null!, 1, 10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Page<int>([], 0, 10, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Page<int>([], 1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Page<int>([], 1, 10, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Page<int>([1, 2], 1, 1, 2));
    }

    // === Helpers ===

    private static (int Number, int Size, int TotalCount, int PageCount, bool HasPrevious, bool HasNext) Shape<T>(Page<T> page)
        => (page.Number, page.Size, page.TotalCount, page.PageCount, page.HasPrevious, page.HasNext);

    private static string OneLine(string sql) => string.Join(' ', sql.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    private static string[] Names(int from, int to) => [.. Enumerable.Range(from, to - from + 1).Select(i => $"e{i:00}")];

    public sealed class Entry : ISoftDeletable
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Group { get; set; }
        public List<Remark> Remarks { get; set; } = [];
        public DateTimeOffset? DeletedAt { get; set; }
    }

    public sealed class Remark
    {
        public int Id { get; set; }
        public int EntryId { get; set; }
        public string Text { get; set; } = "";
    }

    public sealed class Tag
    {
        public int EntryId { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class Reading
    {
        public string Sensor { get; set; } = "";
        public int Value { get; set; }
    }

    public sealed class PageContext(DbContextOptions<PageContext> options) : DatabaseContextBase<PageContext>(options)
    {
        public DbSet<Entry> Entries => Set<Entry>();

        public DbSet<Tag> Tags => Set<Tag>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Entry>().Property(e => e.Id).ValueGeneratedNever();
            modelBuilder.Entity<Tag>().HasKey(t => new { t.EntryId, t.Name });
            modelBuilder.Entity<Reading>().HasNoKey().ToView("Readings");
            base.OnModelCreating(modelBuilder);
        }
    }

    private sealed class Repository<TEntity>(IDbContextFactory<PageContext> factory, IServiceProvider services)
        : SqlServerRepository<TEntity, PageContext>(factory, services)
        where TEntity : class;

    private sealed class NameMappingService : IMappingService
    {
        public TDto? Map<TDto>(object? entity) => entity is Entry e ? (TDto)(object)e.Name : default;

        public IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities) => entities.Select(Map<TDto>).ToList()!;
    }

    private sealed class CommandLog : DbCommandInterceptor
    {
        private readonly List<string> _commands = [];

        public IReadOnlyList<string> Commands
        {
            get
            {
                lock (_commands)
                    return [.. _commands];
            }
        }

        public void Clear()
        {
            lock (_commands)
                _commands.Clear();
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            lock (_commands)
                _commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
