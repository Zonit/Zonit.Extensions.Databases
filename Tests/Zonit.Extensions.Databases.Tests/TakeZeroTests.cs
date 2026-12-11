using Microsoft.EntityFrameworkCore;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>Take(0)</c> is a valid "no rows" request, as in LINQ and EF Core; only negative counts are rejected.
/// </summary>
public class TakeZeroTests
{
    [Fact]
    public async Task Take_Zero_ToListAsync_ReturnsSameAsEmptyTable()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateSeeded());
        var emptyBlogs = new BlogRepository<Blog>(BlogDatabase.CreateEmpty());

        var page = await blogs.OrderBy(b => b.Name).Take(0).ToListAsync();
        var emptyTable = await emptyBlogs.ToListAsync();

        Assert.Empty(emptyTable);
        Assert.Empty(page);
    }

    [Fact]
    public async Task Take_Zero_FromEveryEntryPoint_ReturnsNoRows()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        Assert.Empty(await posts.Take(0).ToListAsync());
        Assert.Empty(await posts.AsQuery().Take(0).ToListAsync());
        Assert.Empty(await posts.Skip(1).Take(0).ToListAsync());
        Assert.Empty(await posts.OrderBy(p => p.Title).Skip(1).Take(0).ToListAsync());
        Assert.Empty(await posts.Where(p => p.IsPublished).Take(0).ToListAsync());
        Assert.Empty(await posts.Include(p => p.Tags).Take(0).ToListAsync());
    }

    [Fact]
    public async Task Take_Zero_EveryExecutor_ReturnsEmptyResult()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());
        var query = posts.OrderBy(p => p.Title).Take(0);

        Assert.Null(await query.FirstOrDefaultAsync());
        Assert.Null(await query.FirstOrDefaultAsync<Post>());
        Assert.Null(await query.FirstOrDefaultAsync());
        Assert.Null(await query.FirstOrDefaultAsync<Post>());
        Assert.Empty(await query.ToListAsync());
        Assert.Empty(await query.ToListAsync<Post>());
        Assert.Empty(await query.ToListAsync(p => p.Title));
        Assert.False(await query.AnyAsync());
        Assert.Equal(0, await query.CountAsync());
    }

    [Fact]
    public async Task Take_Zero_DoesNotQueryTheDatabase()
    {
        var posts = new BlogRepository<Post>(new ThrowingContextFactory());
        var query = posts.Where(p => p.IsPublished).Take(0);

        Assert.Null(await query.FirstOrDefaultAsync());
        Assert.Empty(await query.ToListAsync());
        Assert.Empty(await query.ToListAsync(p => p.Id));
        Assert.False(await query.AnyAsync());
        Assert.Equal(0, await query.CountAsync());
        Assert.Equal(0, await query.UpdateRangeAsync(p => p.Title = "changed"));
        Assert.Equal(0, await query.DeleteRangeAsync());
    }

    [Fact]
    public async Task Take_Zero_UpdateRange_ChangesNothing()
    {
        var factory = BlogDatabase.CreateSeeded();
        var posts = new BlogRepository<Post>(factory);

        var updated = await posts.Where(p => p.IsPublished).Take(0).UpdateRangeAsync(p => p.Title = "changed");

        Assert.Equal(0, updated);
        Assert.Empty(await posts.Where(p => p.Title == "changed").ToListAsync());
    }

    [Fact]
    public void Take_Negative_Throws()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        Assert.Throws<ArgumentOutOfRangeException>(() => posts.Take(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => posts.AsQuery().Take(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => posts.Skip(1).Take(-1));
    }

    [Fact]
    public async Task Take_Positive_StillLimitsRows()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        var page = await posts.OrderBy(p => p.Title).Take(1).ToListAsync();

        Assert.Equal("draft", Assert.Single(page).Title);
    }

    private sealed class ThrowingContextFactory : IDbContextFactory<BlogDbContext>
    {
        public BlogDbContext CreateDbContext()
            => throw new InvalidOperationException("Take(0) must not create a DbContext.");
    }
}
