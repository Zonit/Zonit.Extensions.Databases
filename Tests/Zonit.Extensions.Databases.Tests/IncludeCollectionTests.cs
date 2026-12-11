using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Include/ThenInclude of collection navigations: the overloads taking <c>IEnumerable&lt;T&gt;</c>
/// (filtered includes, navigations typed as <c>IEnumerable&lt;T&gt;</c>, explicit element type)
/// and ThenInclude after a collection.
/// </summary>
public class IncludeCollectionTests
{
    [Fact]
    public async Task Include_FilteredCollection_LoadsOnlyMatchingChildren()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        // Lambda returns IEnumerable<Post> -> Include<TProperty>(Expression<Func<TEntity, IEnumerable<TProperty>?>>)
        var result = await blogs.Include(b => b.Posts.Where(p => p.IsPublished)).ToListAsync();

        var blog = Assert.Single(result);
        Assert.Equal("published", Assert.Single(blog.Posts).Title);
    }

    [Fact]
    public async Task Include_NavigationTypedAsIEnumerable_LoadsCollection()
    {
        var authors = new BlogRepository<Author>(BlogDatabase.CreateSeeded());

        var author = await authors.Include(a => a.Blogs).FirstOrDefaultAsync();

        Assert.Equal("blog", Assert.Single(author!.Blogs).Name);
    }

    [Fact]
    public async Task Include_WithExplicitElementType_ThenInclude_LoadsChildrenOfEachElement()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var result = await blogs.Include<Post>(b => b.Posts).ThenInclude(p => p.Comments).ToListAsync();

        var blog = Assert.Single(result);
        Assert.Equal(2, blog.Posts.Count);
        Assert.Single(blog.Posts.Single(p => p.IsPublished).Comments);
        Assert.Empty(blog.Posts.Single(p => !p.IsPublished).Comments);
    }

    [Fact]
    public async Task Include_NavigationTypedAsIEnumerable_ThenInclude_LoadsChildrenOfEachElement()
    {
        var authors = new BlogRepository<Author>(BlogDatabase.CreateSeeded());

        var author = await authors.Include(a => a.Blogs).ThenInclude(b => b.Posts).FirstOrDefaultAsync();

        Assert.Equal(2, Assert.Single(author!.Blogs).Posts.Count);
    }

    [Fact]
    public async Task ThenInclude_FilteredCollection_LoadsOnlyMatchingChildren()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        // Lambda returns IEnumerable<Tag> -> ThenInclude<TNext>(Expression<Func<TProperty, IEnumerable<TNext>?>>)
        var comment = await comments
            .Include(c => c.Post)
            .ThenInclude(p => p!.Tags.Where(t => t.IsVisible))
            .FirstOrDefaultAsync();

        Assert.NotNull(comment?.Post);
        Assert.Equal("visible", Assert.Single(comment!.Post!.Tags).Name);
    }

    [Fact]
    public async Task Include_FilteredCollection_ThenInclude_LoadsChildrenOfMatchingElements()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var blog = await blogs
            .Include(b => b.Posts.Where(p => p.IsPublished))
            .ThenInclude(p => p.Tags)
            .FirstOrDefaultAsync();

        var post = Assert.Single(blog!.Posts);
        Assert.Equal(2, post.Tags.Count);
    }

    [Fact]
    public async Task Include_ListNavigation_ThenInclude_OnElements_EfCoreIdiom()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        // TProperty is List<Post>; ThenInclude binds to IncludableQueryExtensions.ThenInclude and receives a Post.
        var blog = await blogs.Include(b => b.Posts).ThenInclude(p => p.Comments).FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.Equal("first", Assert.Single(blog.Posts.Single(p => p.IsPublished).Comments).Text);
    }

    [Fact]
    public async Task Include_ListNavigation_FilteredThenInclude_OnElements_EfCoreIdiom()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var blog = await blogs.Include(b => b.Posts).ThenInclude(p => p.Tags.Where(t => t.IsVisible)).FirstOrDefaultAsync();

        Assert.Equal("visible", Assert.Single(blog!.Posts.Single(p => p.IsPublished).Tags).Name);
    }

    [Fact]
    public void ThenIncludeElement_NotImplemented_ThrowsNotSupported()
    {
        IThenIncludableQuery<Blog, List<Post>> query = new ForeignIncludableQuery();

        Assert.Throws<NotSupportedException>(() => query.ThenInclude(p => p.Comments));
    }

    [Fact]
    public async Task Include_ExplicitIEnumerableTypeArgument_StillWorks()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var result = await blogs.Include<IEnumerable<Post>>(b => b.Posts.Where(p => p.IsPublished)).ToListAsync();

        Assert.Single(Assert.Single(result).Posts);
    }

    [Fact]
    public async Task Include_ReferenceNavigation_ThenInclude_StillWorks()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var comment = await comments.Include(c => c.Post).ThenInclude(p => p!.Blog).FirstOrDefaultAsync();

        Assert.NotNull(comment?.Post?.Blog);
    }

    [Fact]
    public async Task Include_ListNavigation_StillWorks()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var blog = await blogs.Include(b => b.Posts).FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
    }

    /// <summary>
    /// A third-party implementation that does not override the default interface member.
    /// </summary>
    private sealed class ForeignIncludableQuery : IThenIncludableQuery<Blog, List<Post>>;
}
