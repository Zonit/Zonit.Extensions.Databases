using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.SqlServer.Extensions;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// A stored <see cref="Url"/> reads back with the rule <c>Url.TryCreate(value, allowRelative: true, ...)</c> applies:
/// absolute and relative URLs as stored, anything that does not parse as <see cref="Url.Empty"/>. Up to 1.1.4 the read
/// used the absolute-only constructor, so one relative URL failed the whole query.
/// </summary>
public class UrlReadTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1")]
    [InlineData("/relative/path?x=1")]
    [InlineData("page.html")]
    [InlineData("//cdn.example.com/x")]
    public void StoredUrl_ReadsAsStored(string stored)
    {
        var url = (Url)new UrlConverter().ConvertFromProvider(stored)!;

        Assert.Equal(stored, url.Value);
    }

    [Theory]
    [InlineData("http://example.com:99999")]
    [InlineData("https://exa mple.com")]
    [InlineData("http://")]
    [InlineData("")]
    [InlineData("   ")]
    public void StoredValueThatDoesNotParse_ReadsAsEmpty(string stored)
    {
        var url = (Url)new UrlConverter().ConvertFromProvider(stored)!;

        Assert.Equal(Url.Empty, url);
        Assert.False(url.HasValue);
    }

    [Fact]
    public async Task Query_WithRelativeAbsoluteAndUnparsableRows_Succeeds()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<LinkContext>().UseSqlite(connection).Options;

        await using (var db = new LinkContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            foreach (var stored in new[] { "https://example.com/a?b=1", "/relative/path?x=1", "http://example.com:99999" })
                await db.Database.ExecuteSqlAsync($"INSERT INTO \"Links\" (\"Address\") VALUES ({stored})");
        }

        await using (var db = new LinkContext(options))
        {
            var addresses = await db.Links.OrderBy(l => l.Id).Select(l => l.Address).ToListAsync();

            Assert.Equal([new Url("https://example.com/a?b=1"), Relative("/relative/path?x=1"), Url.Empty], addresses);
        }
    }

    [Fact]
    public async Task RelativeUrl_RoundTrips()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<LinkContext>().UseSqlite(connection).Options;

        await using (var db = new LinkContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Links.Add(new Link { Address = Relative("/docs/start?step=2") });
            await db.SaveChangesAsync();
        }

        await using (var db = new LinkContext(options))
        {
            Assert.Equal("/docs/start?step=2", (await db.Links.SingleAsync()).Address.Value);
        }
    }

    private static Url Relative(string value)
    {
        Assert.True(Url.TryCreate(value, true, out var url));
        return url;
    }

    public class Link
    {
        public int Id { get; set; }
        public Url Address { get; set; }
    }

    public class LinkContext(DbContextOptions<LinkContext> options) : DatabaseContextBase<LinkContext>(options)
    {
        public DbSet<Link> Links => Set<Link>();
    }
}
