using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// ThenInclude returns a new query and leaves the query it was called on unchanged, like every other builder method.
/// </summary>
public class ThenIncludeImmutabilityTests
{
    [Fact]
    public async Task ThenInclude_DoesNotChangeTheQueryItWasCalledOn()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var withPost = comments.Include(c => c.Post);
        _ = withPost.ThenInclude(p => p!.Blog); // a different query, never executed

        var comment = await withPost.FirstOrDefaultAsync();

        Assert.NotNull(comment?.Post);
        Assert.Null(comment!.Post!.Blog);
    }

    [Fact]
    public async Task ThenInclude_BranchesFromASharedBase_AreIndependent()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());
        var withPost = comments.Include(c => c.Post);

        var withBlog = withPost.ThenInclude(p => p!.Blog);
        var withTags = withPost.ThenInclude(p => p!.Tags);

        var viaBlog = await withBlog.FirstOrDefaultAsync();
        var viaTags = await withTags.FirstOrDefaultAsync();

        Assert.NotNull(viaBlog!.Post!.Blog);
        Assert.Empty(viaBlog.Post.Tags);
        Assert.Null(viaTags!.Post!.Blog);
        Assert.Equal(2, viaTags.Post.Tags.Count);
    }

    [Fact]
    public async Task ThenInclude_DeeperLevel_DoesNotChangeTheShallowerQuery()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var withBlog = comments.Include(c => c.Post).ThenInclude(p => p!.Blog);
        var withOwner = withBlog.ThenInclude(b => b!.Owner);

        var shallow = await withBlog.FirstOrDefaultAsync();
        var deep = await withOwner.FirstOrDefaultAsync();

        Assert.NotNull(shallow!.Post!.Blog);
        Assert.Null(shallow.Post.Blog!.Owner);
        Assert.NotNull(deep!.Post!.Blog!.Owner);
    }

    [Fact]
    public async Task ThenInclude_OnCollectionElements_DoesNotChangeTheQueryItWasCalledOn()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());

        var withPosts = blogs.Include(b => b.Posts);
        _ = withPosts.ThenInclude(p => p.Comments); // IncludableQueryExtensions.ThenInclude

        var blog = await withPosts.FirstOrDefaultAsync();

        Assert.Equal(2, blog!.Posts.Count);
        Assert.All(blog.Posts, p => Assert.Empty(p.Comments));
    }

    [Fact]
    public async Task ThenInclude_KeepsOtherBuilderCalls()
    {
        var comments = new BlogRepository<Comment>(BlogDatabase.CreateSeeded());

        var comment = await comments
            .Where(c => c.Text == "first")
            .Include(c => c.Post)
            .ThenInclude(p => p!.Blog)
            .FirstOrDefaultAsync();

        Assert.Equal("first", comment!.Text);
        Assert.NotNull(comment.Post!.Blog);
    }
}
