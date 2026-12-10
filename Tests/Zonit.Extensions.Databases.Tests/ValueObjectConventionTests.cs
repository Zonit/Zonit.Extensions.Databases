using Microsoft.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Value object mapping in <see cref="DatabaseContextBase{TContext}"/>: converters and facets come from the conventions,
/// and an explicit per-property configuration wins over them.
/// </summary>
public class ValueObjectConventionTests
{
    public class Article
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public Title Title { get; set; }
        public Price Price { get; set; }
        public Culture Culture { get; set; }
    }

    /// <summary>
    /// No configuration of its own: everything comes from the base class.
    /// </summary>
    public class ConventionContext(DbContextOptions<ConventionContext> options)
        : DatabaseContextBase<ConventionContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();
    }

    /// <summary>
    /// Overrides two facets and calls <c>base.OnModelCreating</c> last, the documented pattern.
    /// </summary>
    public class OverrideContext(DbContextOptions<OverrideContext> options)
        : DatabaseContextBase<OverrideContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Article>().Property(a => a.Title).HasMaxLength(100);
            modelBuilder.Entity<Article>().Property(a => a.Price).HasPrecision(10, 2);

            base.OnModelCreating(modelBuilder);
        }
    }

    // No connection is opened: GenerateCreateScript only needs the model and the SQL Server type mappings.
    private static string CreateScript<TContext>(Func<DbContextOptions<TContext>, TContext> create)
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>()
            .UseSqlServer("Server=.;Database=ValueObjectConventionTests;Encrypt=False")
            .Options;

        using var context = create(options);
        return context.Database.GenerateCreateScript();
    }

    [Fact]
    public void Conventions_ConfigureConverterAndFacets()
    {
        var script = CreateScript<ConventionContext>(o => new ConventionContext(o));

        Assert.Contains($"[Title] nvarchar({Title.MaxLength}) NOT NULL", script);
        Assert.Contains("[Price] decimal(19,8) NOT NULL", script);
        Assert.Contains("[Culture] nvarchar(10) NOT NULL", script);
    }

    [Fact]
    public void ExplicitPropertyConfiguration_IsNotOverwrittenByTheBaseClass()
    {
        var script = CreateScript<OverrideContext>(o => new OverrideContext(o));

        Assert.Contains("[Title] nvarchar(100) NOT NULL", script);
        Assert.Contains("[Price] decimal(10,2) NOT NULL", script);
        // Not overridden: still from the convention.
        Assert.Contains("[Culture] nvarchar(10) NOT NULL", script);
    }

    [Fact]
    public async Task ValueObjects_RoundTrip()
    {
        var options = new DbContextOptionsBuilder<ConventionContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var article = new Article
        {
            Title = new Title("Hello"),
            Price = new Price(12.5m),
            Culture = new Culture("pl-PL")
        };

        await using (var write = new ConventionContext(options))
        {
            write.Articles.Add(article);
            await write.SaveChangesAsync();
        }

        await using var read = new ConventionContext(options);
        var loaded = await read.Articles.SingleAsync(a => a.Id == article.Id);

        Assert.Equal(article.Title, loaded.Title);
        Assert.Equal(article.Price, loaded.Price);
        Assert.Equal(article.Culture, loaded.Culture);
    }
}
