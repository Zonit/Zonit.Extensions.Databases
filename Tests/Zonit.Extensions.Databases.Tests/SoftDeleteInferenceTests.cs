using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>SoftDeleteAsync</c> and <c>SoftDeleteRangeAsync</c> are extension methods constrained to
/// <see cref="ISoftDeletable"/>. These calls compile only because the entity type is inferred from every receiver an
/// application holds: the concrete repository class, its own repository interface, <see cref="IDatabaseRepository{TEntity}"/>
/// and each query interface the fluent API returns.
/// </summary>
public sealed class SoftDeleteInferenceTests : IDisposable
{
    #region Model

    public sealed class Shelf : ISoftDeletable
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public List<Book> Books { get; set; } = [];
        public DateTimeOffset? DeletedAt { get; set; }
    }

    public sealed class Book
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public int ShelfId { get; set; }
    }

    public sealed class LibraryContext(DbContextOptions<LibraryContext> options) : DatabaseContextBase<LibraryContext>(options)
    {
        public DbSet<Shelf> Shelves => Set<Shelf>();
        public DbSet<Book> Books => Set<Book>();
    }

    /// <summary>
    /// An application's own repository interface, like <c>IBlogRepository</c> in the Readme.
    /// </summary>
    public interface IShelfRepository : IDatabaseRepository<Shelf>
    {
    }

    public sealed class ShelfRepository(IDbContextFactory<LibraryContext> factory)
        : SqlServerRepository<Shelf, LibraryContext>(factory, null!), IShelfRepository
    {
    }

    #endregion

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly IDbContextFactory<LibraryContext> _factory;

    /// <summary>
    /// Shelves <c>a</c> to <c>h</c>, one book each, none deleted.
    /// </summary>
    public SoftDeleteInferenceTests()
    {
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContextFactory<LibraryContext>(options => options.UseSqlite(_connection));
        _factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<LibraryContext>>();

        using var db = _factory.CreateDbContext();
        db.Database.EnsureCreated();
        db.Shelves.AddRange("abcdefgh".Select(c => new Shelf { Name = c.ToString(), Books = [new Book { Title = $"{c}1" }] }));
        db.SaveChanges();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task SoftDeleteAsync_FromEveryRepositoryType()
    {
        var concrete = new ShelfRepository(_factory);
        IShelfRepository own = concrete;
        IDatabaseRepository<Shelf> general = concrete;
        SqlServerRepository<Shelf, LibraryContext> provider = concrete;

        Assert.True(await concrete.SoftDeleteAsync(await ShelfAsync("a")));
        Assert.True(await concrete.SoftDeleteAsync((await ShelfAsync("b")).Id));
        Assert.True(await own.SoftDeleteAsync(await ShelfAsync("c")));
        Assert.True(await own.SoftDeleteAsync((await ShelfAsync("d")).Id, CancellationToken.None));
        Assert.True(await general.SoftDeleteAsync(await ShelfAsync("e")));
        Assert.True(await provider.SoftDeleteAsync((await ShelfAsync("f")).Id));

        Assert.Equal(["g", "h"], await VisibleAsync());
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_FromEveryQueryInterface()
    {
        var repository = new ShelfRepository(_factory);

        IFilterableQuery<Shelf> filtered = repository.Where(s => s.Name == "a");
        var included = repository.Where(s => s.Name == "b").Include(s => s.Books);
        IOrderedQuery<Shelf> ordered = repository.Where(s => s.Name == "c").OrderBy(s => s.Name).ThenBy(s => s.Id);
        ISkippedQuery<Shelf> skipped = repository.Where(s => s.Name == "d" || s.Name == "e").OrderBy(s => s.Name).Skip(1);
        IExecutableQuery<Shelf> taken = repository.Where(s => s.Name == "f" || s.Name == "g").OrderBy(s => s.Name).Take(1);

        Assert.Equal(1, await filtered.SoftDeleteRangeAsync());
        Assert.Equal(1, await included.SoftDeleteRangeAsync());
        Assert.Equal(1, await ordered.SoftDeleteRangeAsync());
        Assert.Equal(1, await skipped.SoftDeleteRangeAsync());
        Assert.Equal(1, await taken.SoftDeleteRangeAsync(CancellationToken.None));

        // Straight from the repository; nothing left to select.
        Assert.Equal(0, await repository.Take(0).SoftDeleteRangeAsync());
        Assert.Equal(0, await repository.Skip(3).SoftDeleteRangeAsync());
        Assert.Equal(0, await repository.AsQuery().OnlyDeleted().SoftDeleteRangeAsync());

        Assert.Equal(["d", "g", "h"], await VisibleAsync());

        await using var db = await _factory.CreateDbContextAsync();
        Assert.Equal(8, await db.Shelves.IgnoreQueryFilters().CountAsync());
        Assert.Equal(8, await db.Books.CountAsync());
    }

    private async Task<Shelf> ShelfAsync(string name)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Shelves.AsNoTracking().SingleAsync(s => s.Name == name);
    }

    private async Task<List<string>> VisibleAsync()
        => (await new ShelfRepository(_factory).OrderBy(s => s.Name).ToListAsync()).Select(s => s.Name).ToList();
}
