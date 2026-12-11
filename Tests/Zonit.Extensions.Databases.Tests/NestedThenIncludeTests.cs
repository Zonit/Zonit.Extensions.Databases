using Microsoft.Extensions.DependencyInjection;
using System.Linq.Expressions;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// ThenInclude chains deeper than one level, and include trees with sibling branches.
/// </summary>
public class NestedThenIncludeTests
{
    [Fact]
    public async Task ThenInclude_SecondLevel_IsApplied()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var comment = await comments
            .Include(c => c.Post)
            .ThenInclude(p => p!.Blog)
            .ThenInclude(b => b!.Owner)
            .GetFirstAsync();

        Assert.NotNull(comment?.Post);
        Assert.NotNull(comment!.Post!.Blog);
        Assert.Equal("owner", comment.Post.Blog!.Owner?.Name);
    }

    [Fact]
    public async Task ThenInclude_ThirdLevel_ThroughCollections_IsApplied()
    {
        var authors = new BlogRepository<Author>(BlogDatabase.CreateSeeded());

        var author = await authors
            .Include(a => a.Blogs)
            .ThenInclude(b => b.Posts)
            .ThenInclude(p => p.Comments)
            .GetFirstAsync();

        var blog = Assert.Single(author!.Blogs);
        Assert.Equal(2, blog.Posts.Count);
        Assert.Equal("first", Assert.Single(blog.Posts.Single(p => p.IsPublished).Comments).Text);
    }

    [Fact]
    public async Task ThenInclude_ThirdLevel_IsApplied()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var comment = await comments
            .Include(c => c.Post)
            .ThenInclude(p => p!.Blog)
            .ThenInclude(b => b!.Owner)
            .ThenInclude(a => a!.Profile)
            .GetFirstAsync();

        Assert.Equal("bio", comment!.Post!.Blog!.Owner!.Profile?.Bio);
    }

    [Fact]
    public async Task Include_SameNavigationTwice_WithDifferentChains_AppliesBoth()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var comment = await comments
            .Include(c => c.Post)
            .ThenInclude(p => p!.Blog)
            .ThenInclude(b => b!.Owner)
            .Include(c => c.Post)
            .ThenInclude(p => p!.Tags)
            .GetFirstAsync();

        Assert.NotNull(comment!.Post!.Blog!.Owner);
        Assert.Equal(2, comment.Post.Tags.Count);
    }

    [Fact]
    public async Task IncludeTree_WithSiblingBranches_AppliesEveryPath()
    {
        // Include(c => c.Post) with two branches: .ThenInclude(p => p.Blog).ThenInclude(b => b.Owner)
        // and .ThenInclude(p => p.Tags.Where(t => t.IsVisible)). Built directly on the state, as a provider sees it.
        Expression<Func<Comment, Post?>> post = c => c.Post;
        Expression<Func<Post, Blog?>> blog = p => p.Blog;
        Expression<Func<Blog, Author?>> owner = b => b.Owner;
        Expression<Func<Post, IEnumerable<Tag>?>> visibleTags = p => p.Tags.Where(t => t.IsVisible);

        var blogNode = new IncludeInfo { Expression = blog, EntityType = typeof(Post), PropertyType = typeof(Blog) };
        blogNode.ThenIncludes.Add(new IncludeInfo { Expression = owner, EntityType = typeof(Blog), PropertyType = typeof(Author) });

        var root = new IncludeInfo { Expression = post, EntityType = typeof(Comment), PropertyType = typeof(Post) };
        root.ThenIncludes.Add(blogNode);
        root.ThenIncludes.Add(new IncludeInfo
        {
            Expression = visibleTags,
            EntityType = typeof(Post),
            PropertyType = typeof(Tag),
            IsCollection = true
        });

        var query = new DatabaseQueryBuilder<Comment>(
            QueryState<Comment>.Empty.WithInclude(root),
            new ServiceCollection().BuildServiceProvider(),
            new DbContextFactoryAdapter<BlogDbContext>(BlogDatabase.CreateSeeded()),
            SqlServerProvider.Instance);

        var comment = await query.GetFirstAsync();

        Assert.Equal("owner", comment!.Post!.Blog!.Owner?.Name);
        Assert.Equal("visible", Assert.Single(comment.Post.Tags).Name);
    }
}
