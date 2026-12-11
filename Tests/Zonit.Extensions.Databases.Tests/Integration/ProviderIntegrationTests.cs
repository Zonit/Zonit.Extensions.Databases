using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.Migrations;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests.Integration;

/// <summary>
/// The paths SQLite and the in-memory provider cannot cover, on every real provider: column types, bulk statements
/// with ordering and paging, split queries, migrations and their locks, one database per context. Each test runs once
/// per provider whose server is configured (<c>ZONIT_TEST_SQLSERVER</c>, <c>ZONIT_TEST_POSTGRESQL</c>) and is skipped
/// for the others.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProviderIntegrationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    // === Column types ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task ValueObjects_HaveTheirColumnTypes_AndRoundTrip(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<ValueContext>(provider, database);
        var factory = services.GetRequiredService<IDbContextFactory<ValueContext>>();

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            db.Values.AddRange(
                new ValueRow { Id = 1, Ip = new IpAddress("2001:db8::1"), Country = new Country("pl"), Rate = new Percent(23.5m), Vat = null, Key = new Slug("brent-crude"), Agent = UserAgent.FromHeader("curl/8.4.0") },
                new ValueRow { Id = 2, Ip = IpAddress.Empty, Country = Country.Empty, Rate = Percent.Zero, Vat = new Percent(-3.2m), Key = Slug.Empty, Agent = UserAgent.Empty });
            await db.SaveChangesAsync();
        }

        Assert.Equal("varchar(45) NOT NULL", database.ColumnType("Values", "Ip"));
        Assert.Equal("char(2) NOT NULL", database.ColumnType("Values", "Country"));
        Assert.Equal("decimal(18,4) NOT NULL", database.ColumnType("Values", "Rate"));
        Assert.Equal("decimal(18,4) NULL", database.ColumnType("Values", "Vat"));
        Assert.Equal("varchar(120) NOT NULL", database.ColumnType("Values", "Key"));
        Assert.Equal("varchar(512) NOT NULL", database.ColumnType("Values", "Agent"));

        var rows = await provider.Repository<ValueRow, ValueContext>(factory, services).OrderBy(v => v.Id).ToListAsync();

        Assert.Equal(new IpAddress("2001:db8::1"), rows[0].Ip);
        Assert.Equal("PL", rows[0].Country.Value);
        Assert.Equal(new Percent(23.5m), rows[0].Rate);
        Assert.Null(rows[0].Vat);
        Assert.Equal(new Slug("brent-crude"), rows[0].Key);
        Assert.Equal(UserAgent.FromHeader("curl/8.4.0"), rows[0].Agent);

        Assert.Equal(IpAddress.Empty, rows[1].Ip);
        Assert.Equal(Country.Empty, rows[1].Country);
        Assert.Equal(Percent.Zero, rows[1].Rate);
        Assert.Equal(new Percent(-3.2m), rows[1].Vat);
        Assert.Equal(Slug.Empty, rows[1].Key);
        Assert.Equal(UserAgent.Empty, rows[1].Agent);
    }

    // === Bulk statements ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task DeleteRange_OrderBySkipTake_DeletesThatPage(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var counters = provider.Repository<Counter, BlogContext>(factory, services);

        var deleted = await counters.OrderBy(c => c.Name).Skip(1).Take(2).DeleteRangeAsync();

        Assert.Equal(2, deleted);
        Assert.Equal(["a", "d", "e"], (await counters.OrderBy(c => c.Name).ToListAsync()).Select(c => c.Name));
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task SoftDeleteRange_OrderBySkipTake_MarksThatPageOfTheRowsNotDeletedYet(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var notes = provider.Repository<Note, BlogContext>(factory, services);
        var b = (await notes.Where(n => n.Name == "b").FirstOrDefaultAsync())!;
        Assert.True(await notes.SoftDeleteAsync(b.Id));
        var bDeletedAt = (await notes.AsQuery().OnlyDeleted().FirstOrDefaultAsync())!.DeletedAt;

        // The rows not deleted yet are a, c, d, e: the page is c and d.
        var deleted = await notes.OrderBy(n => n.Name).Skip(1).Take(2).SoftDeleteRangeAsync();

        Assert.Equal(2, deleted);
        Assert.Equal(["a", "e"], (await notes.OrderBy(n => n.Name).ToListAsync()).Select(n => n.Name));
        var marked = await notes.AsQuery().OnlyDeleted().OrderBy(n => n.Name).ToListAsync();
        Assert.Equal(["b", "c", "d"], marked.Select(n => n.Name));
        Assert.Equal(bDeletedAt, marked[0].DeletedAt);
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task DeleteRange_SoftDeletableEntity_OrderBySkipTake_DeletesThatPageOfEveryRow(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var notes = provider.Repository<Note, BlogContext>(factory, services);
        var b = (await notes.Where(n => n.Name == "b").FirstOrDefaultAsync())!;
        Assert.True(await notes.SoftDeleteAsync(b.Id));

        // A hard delete bypasses the soft-delete filter: the rows are a, b, c, d, e and the page is b and c.
        var deleted = await notes.OrderBy(n => n.Name).Skip(1).Take(2).DeleteRangeAsync();

        Assert.Equal(2, deleted);
        Assert.Equal(["a", "d", "e"], (await notes.AsQuery().WithDeleted().OrderBy(n => n.Name).ToListAsync()).Select(n => n.Name));
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task UpdateRange_OrderByDescendingTake_UpdatesThatPage_AndKeepsAConcurrentChange(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var counters = provider.Repository<Counter, BlogContext>(factory, services);

        var updated = await counters.OrderByDescending(c => c.Name).Take(2).UpdateRangeAsync(c =>
        {
            // Another writer changes another column of the row after it was loaded.
            using var other = factory.CreateDbContext();
            other.Set<Counter>().Where(x => x.Id == c.Id).ExecuteUpdate(s => s.SetProperty(x => x.Label, "concurrent"));
            c.Hits = 7;
        });

        Assert.Equal(2, updated);
        var rows = await counters.OrderBy(c => c.Name).ToListAsync();
        Assert.Equal([0, 0, 0, 7, 7], rows.Select(c => c.Hits));
        Assert.Equal(["", "", "", "concurrent", "concurrent"], rows.Select(c => c.Label));
    }

    // === Reads ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task Include_CollectionWithPaging_LoadsTheWholeCollectionsOfThatPage(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);

        var page = await provider.Repository<Post, BlogContext>(factory, services)
            .Include(p => p.Comments)
            .OrderBy(p => p.Title)
            .Skip(1)
            .Take(1)
            .ToListAsync();

        var post = Assert.Single(page);
        Assert.Equal("second", post.Title);
        Assert.Equal(["x", "y", "z"], post.Comments.Select(c => c.Text).Order());
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task SoftDelete_HidesTheRow_RestoreBringsItBack(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var posts = provider.Repository<Post, BlogContext>(factory, services);
        var first = (await posts.Where(p => p.Title == "first").FirstOrDefaultAsync())!;

        Assert.True(await posts.SoftDeleteAsync(first.Id));
        Assert.Equal(["second"], (await posts.ToListAsync()).Select(p => p.Title));
        Assert.Equal(["first"], (await posts.AsQuery().OnlyDeleted().ToListAsync()).Select(p => p.Title));

        Assert.True(await posts.RestoreAsync(first.Id));
        Assert.Equal(2, await posts.CountAsync());
    }

    // === Pages (#21) ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task Pages_WithEqualKeys_HoldEveryRowOnce_ForwardAndFromTheEnd(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.Set<Counter>().AddRange(Enumerable.Range(1, 23).Select(i => new Counter { Name = $"n{i:00}", Hits = i % 3 }));
            await db.SaveChangesAsync();
        }

        var counters = provider.Repository<Counter, BlogContext>(factory, services);
        var expected = (await counters.OrderByDescending(c => c.Hits).ThenBy(c => c.Id).ToListAsync()).Select(c => c.Id).ToList();

        var pages = new List<Page<Counter>>();
        for (var number = 1; number <= 6; number++)
            pages.Add(await counters.OrderByDescending(c => c.Hits).ToPageAsync(number, 5));
        var last = await counters.OrderByDescending(c => c.Hits).ToLastPageAsync(5);
        var past = await counters.OrderByDescending(c => c.Hits).ToPageAsync(7, 5);

        Assert.Equal(28, expected.Count);
        Assert.Equal(expected, pages.SelectMany(p => p.Items).Select(c => c.Id));
        Assert.Equal([5, 5, 5, 5, 5, 3], pages.Select(p => p.Items.Count));
        Assert.Equal(expected[25..], last.Items.Select(c => c.Id));
        Assert.Equal((6, 28, 6), (last.Number, last.TotalCount, last.PageCount));
        Assert.Empty(past.Items);
        Assert.Equal((28, 6), (past.TotalCount, past.PageCount));
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task Pages_WithIncludeAndSoftDelete_CountAndLoadTheVisibleRows(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var posts = provider.Repository<Post, BlogContext>(factory, services);

        var second = await posts.Include(p => p.Comments).OrderBy(p => p.Title).ToPageAsync(2, 1);
        Assert.Equal("second", Assert.Single(second.Items).Title);
        Assert.Equal(["x", "y", "z"], second.Items[0].Comments.Select(c => c.Text).Order());
        Assert.Equal(2, second.TotalCount);

        var first = (await posts.Where(p => p.Title == "first").FirstOrDefaultAsync())!;
        Assert.True(await posts.SoftDeleteAsync(first.Id));

        var titles = await posts.OrderBy(p => p.Title).ToLastPageAsync(p => p.Title, 10);
        Assert.Equal(["second"], titles.Items);
        Assert.Equal((1, 1), (titles.Number, titles.TotalCount));
    }

    // === Edits (#4) ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task Update_GraphWithTwoCopiesOfOneRow_Saves_AndUpdateByIdWritesOnlyTheChangedColumn(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        await using var services = Services<BlogContext>(provider, database);
        var factory = await SeedAsync(services);
        var posts = provider.Repository<Post, BlogContext>(factory, services);

        var post = (await posts.Include(p => p.Comments).ThenInclude(c => c.Author).Where(p => p.Title == "second").FirstOrDefaultAsync())!;
        Assert.NotSame(post.Comments[0].Author, post.Comments[1].Author);

        post.Title = "second, edited";
        await posts.UpdateAsync(post);

        await posts.UpdateAsync(post.Id, p =>
        {
            using var other = factory.CreateDbContext();
            other.Set<Post>().Where(x => x.Id == p.Id).ExecuteUpdate(s => s.SetProperty(x => x.Title, "renamed"));
            p.Hits = 3;
        });

        var row = (await posts.Where(p => p.Id == post.Id).FirstOrDefaultAsync())!;
        Assert.Equal("renamed", row.Title);
        Assert.Equal(3, row.Hits);
    }

    // === Migrations ===

    [Theory, SqlServerData, PostgreSqlData]
    public async Task GatedMigration_RunsAtStartup_QueriesWaitForIt_AndTheHealthCheckIsHealthy(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var database = provider.CreateDatabase();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Raw"] = database.ConnectionString });
        provider.AddDb<MigratingDbContext>(builder.Services, migration => migration.Mode = MigrationMode.Gated);
        builder.Services.AddHealthChecks();
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(Timeout);

        var factory = host.Services.GetRequiredService<IDbContextFactory<MigratingDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>(database.CountSql("Items")).SingleAsync().WaitAsync(Timeout));
            Assert.Equal([CreateItemsMigration.Id], await db.Database.GetAppliedMigrationsAsync());
        }

        var health = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        Assert.Equal(HealthStatus.Healthy, health.Status);

        await host.StopAsync();
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task TwoContexts_OnTwoDatabases_EachMigratesItsOwn(string providerName)
    {
        var provider = IntegrationProvider.Get(providerName);
        using var shared = provider.CreateDatabase();
        using var other = provider.CreateDatabase();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Raw"] = shared.ConnectionString,
            [$"Database:Contexts:{nameof(OtherMigratingDbContext)}:Raw"] = other.ConnectionString,
        });
        provider.AddDb<MigratingDbContext>(builder.Services, migration => migration.Mode = MigrationMode.Blocking);
        provider.AddDb<OtherMigratingDbContext>(builder.Services, migration => migration.Mode = MigrationMode.Blocking);
        using var host = builder.Build();

        await host.StartAsync().WaitAsync(Timeout);

        Assert.True(shared.TableExists("Items"));
        Assert.False(shared.TableExists("Others"));
        Assert.True(other.TableExists("Others"));
        Assert.False(other.TableExists("Items"));

        await host.StopAsync();
    }

    // === Helpers ===

    private static ServiceProvider Services<TContext>(IntegrationProvider provider, IIntegrationDatabase database) where TContext : DbContext
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Raw"] = database.ConnectionString })
            .Build());
        provider.AddDb<TContext>(services, migration => migration.AutoMigrate = false);
        return services.BuildServiceProvider();
    }

    private static async Task<IDbContextFactory<BlogContext>> SeedAsync(IServiceProvider provider)
    {
        var factory = provider.GetRequiredService<IDbContextFactory<BlogContext>>();
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var ann = new Author { Id = Guid.NewGuid(), Name = "Ann" };
        db.Authors.Add(ann);
        db.Posts.AddRange(
            new Post { Id = Guid.NewGuid(), Title = "first", Comments = [new Comment { Id = Guid.NewGuid(), Text = "w", AuthorId = ann.Id }] },
            new Post
            {
                Id = Guid.NewGuid(),
                Title = "second",
                Comments =
                [
                    new Comment { Id = Guid.NewGuid(), Text = "x", AuthorId = ann.Id },
                    new Comment { Id = Guid.NewGuid(), Text = "y", AuthorId = ann.Id },
                    new Comment { Id = Guid.NewGuid(), Text = "z", AuthorId = ann.Id },
                ],
            });
        db.Counters.AddRange(new[] { "c", "a", "e", "b", "d" }.Select(name => new Counter { Name = name }));
        db.Notes.AddRange(new[] { "c", "a", "e", "b", "d" }.Select(name => new Note { Name = name }));
        await db.SaveChangesAsync();

        return factory;
    }

    // === Model ===

    public sealed class ValueRow
    {
        public int Id { get; set; }
        public IpAddress Ip { get; set; }
        public Country Country { get; set; }
        public Percent Rate { get; set; }
        public Percent? Vat { get; set; }
        public Slug Key { get; set; }
        public UserAgent Agent { get; set; }
    }

    public sealed class ValueContext(DbContextOptions<ValueContext> options) : IntegrationContext(options)
    {
        public DbSet<ValueRow> Values => Set<ValueRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ValueRow>().ToTable("Values").Property(v => v.Id).ValueGeneratedNever();
            base.OnModelCreating(modelBuilder);
        }
    }

    public sealed class Counter
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Label { get; set; } = "";
        public int Hits { get; set; }
    }

    public sealed class Note : ISoftDeletable
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public DateTimeOffset? DeletedAt { get; set; }
    }

    public sealed class Author
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class Post : ISoftDeletable
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public int Hits { get; set; }
        public List<Comment> Comments { get; set; } = [];
        public DateTimeOffset? DeletedAt { get; set; }
    }

    public sealed class Comment
    {
        public Guid Id { get; set; }
        public string Text { get; set; } = "";
        public Guid PostId { get; set; }
        public Guid AuthorId { get; set; }
        public Author? Author { get; set; }
    }

    public sealed class BlogContext(DbContextOptions<BlogContext> options) : IntegrationContext(options)
    {
        public DbSet<Author> Authors => Set<Author>();
        public DbSet<Post> Posts => Set<Post>();
        public DbSet<Comment> Comments => Set<Comment>();
        public DbSet<Counter> Counters => Set<Counter>();
        public DbSet<Note> Notes => Set<Note>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Post>().HasMany(p => p.Comments).WithOne().HasForeignKey(c => c.PostId);
            modelBuilder.Entity<Comment>().HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
            base.OnModelCreating(modelBuilder);
        }
    }

    /// <summary>
    /// The conventions every provider's <c>DatabaseContextBase</c> applies (value objects, the soft-delete filter,
    /// ignored extension properties), so one model runs on each provider. <c>ProviderContextBaseTests</c> checks that
    /// the provider bases apply exactly these.
    /// </summary>
    public abstract class IntegrationContext(DbContextOptions options) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            ModelConventions.UseValueObjectConventions(configurationBuilder);
            ModelConventions.UseSoftDeleteFilter(configurationBuilder);
            base.ConfigureConventions(configurationBuilder);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ModelConventions.IgnoreExtensionProperties(modelBuilder);
            base.OnModelCreating(modelBuilder);
        }
    }
}
