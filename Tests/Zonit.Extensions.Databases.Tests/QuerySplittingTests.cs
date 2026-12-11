using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Query splitting: a query that loads a collection is split unless the context or the query says otherwise, and a
/// split read that hits <see cref="DbQueryConcurrencyException"/> is run once more.
/// </summary>
/// <remarks>
/// Runs on SQLite (InMemory has no SQL statements to count). A split query runs one SELECT per loaded collection.
/// </remarks>
public sealed class QuerySplittingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly SelectCounter _selects = new();

    public QuerySplittingTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private IDbContextFactory<BlogDbContext> CreateFactory(
        Action<SqliteDbContextOptionsBuilder>? configureSqlite = null,
        params IInterceptor[] interceptors)
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogDbContext>(options => options
            .UseSqlite(_connection, sqlite => configureSqlite?.Invoke(sqlite))
            .AddInterceptors([_selects, .. interceptors]));

        var factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<BlogDbContext>>();

        using (var db = factory.CreateDbContext())
        {
            if (db.Database.EnsureCreated())
                BlogDatabase.Seed(db);
        }

        _selects.Reset();
        return factory;
    }

    #region Default policy

    [Fact]
    public async Task CollectionInclude_RunsAsSplitQuery()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());

        var blog = await repository.AsQuery().Include(b => b.Posts).FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.Equal(2, _selects.Count);
    }

    [Fact]
    public async Task ReferenceInclude_RunsAsOneStatement()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());

        var blog = await repository.AsQuery().Include(b => b.Owner).FirstOrDefaultAsync();

        Assert.Equal("owner", blog!.Owner!.Name);
        Assert.Equal(1, _selects.Count);
    }

    [Fact]
    public async Task CollectionBelowReferenceInclude_RunsAsSplitQuery()
    {
        var repository = new BlogRepository<Comment>(CreateFactory());

        var comment = await repository.AsQuery()
            .Include(c => c.Post)
            .ThenInclude(p => p!.Tags)
            .FirstOrDefaultAsync();

        Assert.Equal(2, comment!.Post!.Tags.Count);
        Assert.Equal(2, _selects.Count);
    }

    [Fact]
    public async Task CollectionProjection_RunsAsSplitQuery()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());

        var result = await repository.AsQuery()
            .ToListAsync(b => new { b.Name, Titles = b.Posts.Select(p => p.Title).ToList() });

        Assert.Equal(2, Assert.Single(result).Titles.Count);
        Assert.Equal(2, _selects.Count);
    }

    [Fact]
    public async Task NoInclude_RunsAsOneStatement()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());

        Assert.NotNull(await repository.AsQuery().ToListAsync());
        Assert.Equal(1, _selects.Count);
    }

    [Fact]
    public async Task ContextSplittingBehavior_IsRespected()
    {
        var factory = CreateFactory(sqlite => sqlite.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery));
        var repository = new BlogRepository<Blog>(factory);

        var blog = await repository.AsQuery().Include(b => b.Posts).FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.Equal(1, _selects.Count);
    }

    #endregion

    #region Per-query override

    [Fact]
    public async Task AsSingleQuery_LoadsTheCollectionInOneStatement()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());

        var blog = await repository.AsQuery().Include(b => b.Posts).AsSingleQuery().FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.Equal(1, _selects.Count);
    }

    [Fact]
    public async Task AsSplitQuery_WinsOverTheContextBehavior()
    {
        var factory = CreateFactory(sqlite => sqlite.UseQuerySplittingBehavior(QuerySplittingBehavior.SingleQuery));
        var repository = new BlogRepository<Blog>(factory);

        var blog = await repository.AsQuery().AsSplitQuery().Include(b => b.Posts).FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.Equal(2, _selects.Count);
    }

    [Fact]
    public async Task AsSingleQuery_DoesNotChangeTheQueryItWasCalledOn()
    {
        var repository = new BlogRepository<Blog>(CreateFactory());
        var split = repository.AsQuery().Include(b => b.Posts);

        _ = split.AsSingleQuery();
        await split.FirstOrDefaultAsync();

        Assert.Equal(2, _selects.Count);
    }

    #endregion

    #region DbQueryConcurrencyException

    [Fact]
    public async Task ConcurrencyException_ReadIsRetriedOnce()
    {
        var failure = new ConcurrencyFailureInterceptor(failures: 1);
        var repository = new BlogRepository<Blog>(CreateFactory(interceptors: failure));

        var blogs = await repository.AsQuery().Include(b => b.Posts).ToListAsync();

        Assert.Equal(2, Assert.Single(blogs).Posts.Count);
        Assert.Equal(1, failure.Thrown);
        // Blogs + Posts (failed), then Blogs + Posts again.
        Assert.Equal(4, _selects.Count);
    }

    [Fact]
    public async Task ConcurrencyException_SecondFailurePropagates()
    {
        var failure = new ConcurrencyFailureInterceptor(failures: 2);
        var repository = new BlogRepository<Blog>(CreateFactory(interceptors: failure));

        await Assert.ThrowsAsync<DbQueryConcurrencyException>(
            () => repository.AsQuery().Include(b => b.Posts).FirstOrDefaultAsync());

        Assert.Equal(2, failure.Thrown);
    }

    #endregion

    /// <summary>
    /// Counts the SELECT statements executed.
    /// </summary>
    private sealed class SelectCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => _count;

        public void Reset() => _count = 0;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            CountSelect(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            CountSelect(command);
            return ValueTask.FromResult(result);
        }

        private void CountSelect(DbCommand command)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
                Interlocked.Increment(ref _count);
        }
    }

    /// <summary>
    /// Throws <see cref="DbQueryConcurrencyException"/> from the statement that loads the posts, the way EF Core does
    /// when the second statement of a split query cannot be matched to the first, the first <c>failures</c> times.
    /// </summary>
    private sealed class ConcurrencyFailureInterceptor(int failures) : DbCommandInterceptor
    {
        private int _thrown;

        public int Thrown => _thrown;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("JOIN \"Posts\"", StringComparison.Ordinal) && _thrown < failures)
            {
                _thrown++;
                throw new DbQueryConcurrencyException("Simulated concurrent change between split-query statements.");
            }

            return ValueTask.FromResult(result);
        }
    }
}
