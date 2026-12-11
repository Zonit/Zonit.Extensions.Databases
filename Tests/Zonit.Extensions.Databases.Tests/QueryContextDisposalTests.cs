using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel.DataAnnotations.Schema;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Entities;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Every query executor creates its own DbContext and disposes it before returning.
/// </summary>
public class QueryContextDisposalTests
{
    [Fact]
    public async Task EveryExecutor_DisposesTheContextItCreates()
    {
        var factory = new TrackingFactory(CreateFactory(pooled: false));
        var blogs = new SqlServerRepository<Blog, CountingDbContext>(factory, new ServiceCollection().BuildServiceProvider());

        var executors = new (string Name, Func<Task> Run)[]
        {
            ("FirstOrDefaultAsync", () => blogs.Where(b => b.Name == "blog").FirstOrDefaultAsync()),
            ("FirstOrDefaultAsync<TDto>", () => blogs.Where(b => b.Name == "blog").FirstOrDefaultAsync<Blog>()),
            ("FirstOrDefaultAsync", () => blogs.FirstOrDefaultAsync()),
            ("FirstOrDefaultAsync<TDto>", () => blogs.AsQuery().FirstOrDefaultAsync<Blog>()),
            ("ToListAsync", () => blogs.ToListAsync()),
            ("ToListAsync<TDto>", () => blogs.AsQuery().ToListAsync<Blog>()),
            ("ToListAsync (Include, paged)", () => blogs.Include(b => b.Posts).OrderBy(b => b.Name).Skip(0).Take(5).ToListAsync()),
            ("ToListAsync (no rows)", () => blogs.Where(b => b.Name == "missing").ToListAsync()),
            ("ToListAsync (projection)", () => blogs.AsQuery().ToListAsync(b => b.Name)),
            ("AnyAsync", () => blogs.AnyAsync()),
            ("CountAsync", () => blogs.CountAsync()),
            ("UpdateRangeAsync", () => blogs.Where(b => b.Name == "blog").UpdateRangeAsync(b => b.Name = "blog")),
        };

        foreach (var (name, run) in executors)
        {
            var before = factory.Created.Count;

            await run();

            Assert.True(factory.Created.Count == before + 1, $"{name} should create exactly one context.");
            Assert.True(factory.Created.All(c => c.IsDisposed), $"{name} left its context undisposed.");
        }
    }

    [Fact]
    public async Task Results_AreUsable_AfterTheContextIsDisposed()
    {
        var factory = new TrackingFactory(CreateFactory(pooled: false));
        var blogs = new SqlServerRepository<Blog, CountingDbContext>(factory, new ServiceCollection().BuildServiceProvider());

        var blog = await blogs.Include(b => b.Posts).ThenInclude(p => p.Comments).FirstOrDefaultAsync();

        Assert.True(Assert.Single(factory.Created).IsDisposed);
        Assert.Equal(2, blog!.Posts.Count);
        Assert.Single(blog.Posts.Single(p => p.IsPublished).Comments);
    }

    [Fact]
    public async Task Extensions_AreAppliedAfterTheContextIsDisposed()
    {
        var factory = new TrackingFactory(CreateFactory(pooled: false));
        var services = new ServiceCollection();
        services.AddDatabaseExtension<Editor, EditorExtension>();
        var notes = new SqlServerRepository<Note, CountingDbContext>(factory, services.BuildServiceProvider());

        var single = await notes.Extension(n => n.Editor).FirstOrDefaultAsync();
        var list = await notes.Extension(n => n.Editor).ToListAsync();

        Assert.Equal("loaded", single!.Editor?.Name);
        Assert.Equal("loaded", Assert.Single(list).Editor?.Name);
        Assert.Equal(2, factory.Created.Count);
        Assert.All(factory.Created, c => Assert.True(c.IsDisposed));
    }

    [Fact]
    public async Task PooledFactory_SequentialReads_ReuseOnePooledContext()
    {
        var factory = new TrackingFactory(CreateFactory(pooled: true));
        var blogs = new SqlServerRepository<Blog, CountingDbContext>(factory, new ServiceCollection().BuildServiceProvider());

        for (var i = 0; i < 5; i++)
        {
            await blogs.ToListAsync();
            await blogs.CountAsync();
        }

        // A context that is never disposed never returns to the pool, so every read would rent a new one.
        Assert.Equal(10, factory.Created.Count);
        Assert.Single(factory.Created.Distinct());
    }

    private static IDbContextFactory<CountingDbContext> CreateFactory(bool pooled)
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();

        if (pooled)
            services.AddPooledDbContextFactory<CountingDbContext>(o => o.UseInMemoryDatabase(databaseName));
        else
            services.AddDbContextFactory<CountingDbContext>(o => o.UseInMemoryDatabase(databaseName));

        var factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<CountingDbContext>>();

        using var db = factory.CreateDbContext();
        var blog = new Blog { Name = "blog" };
        var published = new Post { Title = "published", IsPublished = true, Blog = blog };
        published.Comments.Add(new Comment { Text = "first" });
        db.AddRange(blog, published, new Post { Title = "draft", Blog = blog });
        db.Add(new Note { Text = "note", EditorId = Guid.NewGuid() });
        db.SaveChanges();

        return factory;
    }

    /// <summary>
    /// Records every context handed out to the repository.
    /// </summary>
    private sealed class TrackingFactory(IDbContextFactory<CountingDbContext> inner) : IDbContextFactory<CountingDbContext>
    {
        public List<CountingDbContext> Created { get; } = [];

        public CountingDbContext CreateDbContext()
        {
            var context = inner.CreateDbContext();
            Created.Add(context);
            return context;
        }
    }
}

public class CountingDbContext(DbContextOptions<CountingDbContext> options) : DbContext(options)
{
    public bool IsDisposed { get; private set; }

    public DbSet<Blog> Blogs => Set<Blog>();
    public DbSet<Note> Notes => Set<Note>();

    public override void Dispose()
    {
        IsDisposed = true;
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return base.DisposeAsync();
    }
}

public class Note
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = string.Empty;
    public Guid? EditorId { get; set; }

    /// <summary>
    /// Loaded by <see cref="EditorExtension"/>, not by EF Core.
    /// </summary>
    [NotMapped]
    public Editor? Editor { get; set; }
}

public class Editor
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class EditorExtension : IDatabaseExtension<Editor>
{
    public Task<Editor?> InitializeAsync(Guid id, CancellationToken cancellationToken = default)
        => Task.FromResult<Editor?>(new Editor { Id = id, Name = "loaded" });
}
