using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Entities;

namespace Zonit.Extensions.Databases.Tests.Infrastructure;

/// <summary>
/// InMemory context with a small object graph for Include/ThenInclude and paging tests.
/// </summary>
public class BlogDbContext(DbContextOptions<BlogDbContext> options) : DbContext(options)
{
    public DbSet<Author> Authors => Set<Author>();
    public DbSet<AuthorProfile> AuthorProfiles => Set<AuthorProfile>();
    public DbSet<Blog> Blogs => Set<Blog>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<Comment> Comments => Set<Comment>();
}

/// <summary>
/// Repository over <see cref="BlogDbContext"/> for any entity of the blog model.
/// </summary>
public class BlogRepository<TEntity>(IDbContextFactory<BlogDbContext> contextFactory)
    : SqlServerRepository<TEntity, BlogDbContext>(contextFactory, null!)
    where TEntity : class;

/// <summary>
/// Creates InMemory <see cref="BlogDbContext"/> factories.
/// </summary>
public static class BlogDatabase
{
    /// <summary>
    /// Creates an empty database.
    /// </summary>
    public static IDbContextFactory<BlogDbContext> CreateEmpty()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<BlogDbContext>>();
    }

    /// <summary>
    /// Creates a database with one author ("owner", profile bio "bio") who owns one blog ("blog"). The blog has a
    /// published post ("published", one comment, a visible and a hidden tag) and an unpublished post ("draft",
    /// nothing attached).
    /// </summary>
    public static IDbContextFactory<BlogDbContext> CreateSeeded()
    {
        var factory = CreateEmpty();

        using var db = factory.CreateDbContext();
        Seed(db);

        return factory;
    }

    /// <summary>
    /// Adds the data described on <see cref="CreateSeeded"/> to <paramref name="db"/>.
    /// </summary>
    public static void Seed(BlogDbContext db)
    {
        var owner = new Author { Name = "owner", Profile = new AuthorProfile { Bio = "bio" } };
        var blog = new Blog { Name = "blog", Owner = owner };
        var published = new Post { Title = "published", IsPublished = true, Blog = blog };
        var draft = new Post { Title = "draft", IsPublished = false, Blog = blog };
        published.Tags.Add(new Tag { Name = "visible", IsVisible = true });
        published.Tags.Add(new Tag { Name = "hidden", IsVisible = false });
        published.Comments.Add(new Comment { Text = "first" });
        db.AddRange(owner, blog, published, draft);
        db.SaveChanges();
    }
}
