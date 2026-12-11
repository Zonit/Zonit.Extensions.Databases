using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>DeleteRangeAsync</c>, <c>SoftDeleteRangeAsync</c> and <c>UpdateRangeAsync</c> affect the rows the query selects,
/// ordering and paging included: the same rows <c>ToListAsync</c> returns (#28). Before 1.1.5 the first and the last
/// ignored <c>OrderBy</c>, <c>Skip</c> and <c>Take</c> and affected every row matching the filter. SQLite, because the
/// InMemory provider cannot run <c>ExecuteDelete</c>.
/// </summary>
public sealed class BulkOperationPagingTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly IDbContextFactory<TestDbContext> _factory;
    private readonly TestEntityRepository _repository;

    /// <summary>
    /// Ten rows, <c>item01</c> to <c>item10</c>.
    /// </summary>
    public BulkOperationPagingTests()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContextFactory<TestDbContext>(options => options.UseSqlite(_connection));
        _factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<TestDbContext>>();

        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
        db.TestEntities.AddRange(Enumerable.Range(1, 10).Select(i => new TestEntity { Name = $"item{i:00}" }));
        db.SaveChanges();

        _repository = new TestEntityRepository(_factory);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task DeleteRange_OrderByTake_DeletesOnlyThatPage()
    {
        var deleted = await _repository.OrderBy(e => e.Name).Take(3).DeleteRangeAsync();

        Assert.Equal(3, deleted);
        Assert.Equal(Items(4, 10), await NamesAsync());
    }

    [Fact]
    public async Task DeleteRange_OrderByDescendingSkip_KeepsTheSkippedRows()
    {
        // "Keep the newest four": everything after the first four rows in this order is deleted.
        var deleted = await _repository.OrderByDescending(e => e.Name).Skip(4).DeleteRangeAsync();

        Assert.Equal(6, deleted);
        Assert.Equal(Items(7, 10), await NamesAsync());
    }

    [Fact]
    public async Task DeleteRange_WhereOrderBySkipTake_DeletesOnlyThatPageOfTheMatchingRows()
    {
        var deleted = await _repository
            .Where(e => e.Name != "item01")
            .OrderBy(e => e.Name)
            .Skip(2)
            .Take(3)
            .DeleteRangeAsync();

        Assert.Equal(3, deleted);
        Assert.Equal([.. Items(1, 3), .. Items(7, 10)], await NamesAsync());
    }

    [Fact]
    public async Task DeleteRange_DeletesTheRowsGetListReturns()
    {
        var query = _repository.Where(e => e.Name != "item05").OrderByDescending(e => e.Name).Skip(1).Take(4);

        var page = (await query.ToListAsync()).Select(e => e.Name).ToList();
        var deleted = await query.DeleteRangeAsync();

        Assert.Equal(["item09", "item08", "item07", "item06"], page);
        Assert.Equal(page.Count, deleted);
        Assert.Equal(Items(1, 10).Except(page), await NamesAsync());
    }

    [Fact]
    public async Task DeleteRange_WithoutPaging_DeletesEveryMatchingRow()
    {
        var deleted = await _repository.Where(e => e.Name.StartsWith("item0")).OrderBy(e => e.Name).DeleteRangeAsync();

        Assert.Equal(9, deleted);
        Assert.Equal(["item10"], await NamesAsync());
    }

    [Fact]
    public async Task SoftDeleteRange_OrderByTake_MarksOnlyThatPage()
    {
        var repository = await SeedSoftDeletableAsync();

        var deleted = await repository.OrderBy(e => e.Name).Take(3).SoftDeleteRangeAsync();

        Assert.Equal(3, deleted);
        Assert.Equal(Items(1, 3), await SoftDeletedNamesAsync());
    }

    [Fact]
    public async Task SoftDeleteRange_WhereOrderByDescendingSkipTake_MarksOnlyThatPageOfTheMatchingRows()
    {
        var repository = await SeedSoftDeletableAsync();

        var deleted = await repository
            .Where(e => e.Name != "item10")
            .OrderByDescending(e => e.Name)
            .Skip(2)
            .Take(3)
            .SoftDeleteRangeAsync();

        Assert.Equal(3, deleted);
        Assert.Equal(Items(5, 7), await SoftDeletedNamesAsync());
    }

    [Fact]
    public async Task SoftDeleteRange_MarksTheRowsGetListReturns()
    {
        var repository = await SeedSoftDeletableAsync();
        var query = repository.Where(e => e.Name != "item05").OrderByDescending(e => e.Name).Skip(1).Take(4);

        var page = (await query.ToListAsync()).Select(e => e.Name).ToList();
        var deleted = await query.SoftDeleteRangeAsync();

        Assert.Equal(["item09", "item08", "item07", "item06"], page);
        Assert.Equal(page.Count, deleted);
        Assert.Equal(page.Order(), await SoftDeletedNamesAsync());
    }

    [Fact]
    public async Task SoftDeleteRange_PageWithNoRows_MarksNothing()
    {
        var repository = await SeedSoftDeletableAsync();

        var deleted = await repository.OrderBy(e => e.Name).Skip(10).SoftDeleteRangeAsync();

        Assert.Equal(0, deleted);
        Assert.Empty(await SoftDeletedNamesAsync());
    }

    [Fact]
    public async Task UpdateRange_OrderByTake_UpdatesOnlyThatPage()
    {
        var updated = await _repository.OrderBy(e => e.Name).Take(2).UpdateRangeAsync(e => e.Name += "-updated");

        Assert.Equal(2, updated);
        Assert.Equal(["item01-updated", "item02-updated", .. Items(3, 10)], await NamesAsync());
    }

    [Fact]
    public async Task UpdateRange_OrderByDescendingSkipTake_UpdatesOnlyThatPage()
    {
        var updated = await _repository
            .Where(e => e.Name != "item10")
            .OrderByDescending(e => e.Name)
            .Skip(1)
            .Take(2)
            .UpdateRangeAsync(e => e.Name += "-updated");

        Assert.Equal(2, updated);
        Assert.Equal([.. Items(1, 6), "item07-updated", "item08-updated", "item09", "item10"], await NamesAsync());
    }

    [Fact]
    public async Task UpdateRange_WithoutPaging_UpdatesEveryMatchingRow()
    {
        var updated = await _repository.Where(e => e.Name != "item01").UpdateRangeAsync(e => e.Name += "-updated");

        Assert.Equal(9, updated);
        Assert.Equal(["item01", .. Items(2, 10).Select(name => name + "-updated")], await NamesAsync());
    }

    [Fact]
    public async Task UpdateRange_PageWithNoRows_UpdatesNothing()
    {
        var updated = await _repository.OrderBy(e => e.Name).Skip(10).UpdateRangeAsync(e => e.Name += "-updated");

        Assert.Equal(0, updated);
        Assert.Equal(Items(1, 10), await NamesAsync());
    }

    private static List<string> Items(int first, int last)
        => Enumerable.Range(first, last - first + 1).Select(i => $"item{i:00}").ToList();

    /// <summary>
    /// Ten soft-deletable rows, <c>item01</c> to <c>item10</c>, none deleted.
    /// </summary>
    private async Task<SoftDeletableEntityRepository> SeedSoftDeletableAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        db.SoftDeletableEntities.AddRange(Enumerable.Range(1, 10).Select(i => new SoftDeletableEntity { Name = $"item{i:00}" }));
        await db.SaveChangesAsync();

        return new SoftDeletableEntityRepository(_factory);
    }

    private async Task<List<string>> SoftDeletedNamesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await db.SoftDeletableEntities.ToListAsync();

        Assert.Equal(10, rows.Count);
        return rows.Where(e => e.DeletedAt is not null).Select(e => e.Name).Order(StringComparer.Ordinal).ToList();
    }

    private async Task<List<string>> NamesAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.TestEntities.OrderBy(e => e.Name).Select(e => e.Name).ToListAsync();
    }
}
