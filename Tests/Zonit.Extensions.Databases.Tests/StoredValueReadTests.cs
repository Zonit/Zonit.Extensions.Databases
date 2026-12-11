using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.SqlServer.Extensions;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Stored rows are an archive: a value 1.1.x accepted reads back unchanged even where Zonit.Extensions 11.0 rejects
/// it as input — a currency code that left the list, a title or description that fit by graphemes but not by UTF-16
/// chars, a URL longer than 2048 — and writes back unchanged when the row is saved again.
/// </summary>
public class StoredValueReadTests
{
    private const string Emoji = "\U0001F600"; // one grapheme, two UTF-16 code units

    private static readonly string LongTitle = string.Concat(Enumerable.Repeat(Emoji, 31));          // 62 chars
    private static readonly string LongDescription = string.Concat(Enumerable.Repeat(Emoji, 100));   // 200 chars
    private static readonly string LongUrl = "https://example.com/report?token=" + new string('a', 3000);

    // ===== Converters =====

    [Theory]
    [InlineData("GBX")]
    [InlineData("ABC1")]
    [InlineData("TOKEN12345")]
    public void An_unlisted_stored_currency_code_reads_back_unchanged(string stored)
    {
        var currency = (Currency)new CurrencyConverter().ConvertFromProvider(stored)!;

        Assert.Equal(stored, currency.Code);
        Assert.True(currency.HasValue);
        Assert.False(currency.IsKnown);
        Assert.Equal(stored, new CurrencyConverter().ConvertToProvider(currency));
    }

    [Theory]
    [InlineData("GBX")]
    [InlineData("ABC1")]
    public void An_unlisted_currency_code_is_still_rejected_as_input(string code)
    {
        Assert.Throws<ArgumentException>(() => new Currency(code));
        Assert.False(Currency.TryCreate(code, out _));
    }

    [Fact]
    public void A_listed_stored_currency_code_reads_as_the_listed_currency()
    {
        var currency = (Currency)new CurrencyConverter().ConvertFromProvider("PLN")!;

        Assert.Equal(new Currency("PLN"), currency);
        Assert.True(currency.IsKnown);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_stored_value_reads_as_empty(string stored)
    {
        Assert.Equal(Currency.Empty, (Currency)new CurrencyConverter().ConvertFromProvider(stored)!);
        Assert.Equal(Title.Empty, (Title)new TitleConverter().ConvertFromProvider(stored)!);
        Assert.Equal(Description.Empty, (Description)new DescriptionConverter().ConvertFromProvider(stored)!);
        Assert.Equal(Url.Empty, (Url)new UrlConverter().ConvertFromProvider(stored)!);
    }

    [Fact]
    public void Text_valid_by_graphemes_reads_back_unchanged()
    {
        Assert.Equal(LongTitle, ((Title)new TitleConverter().ConvertFromProvider(LongTitle)!).Value);
        Assert.Equal(LongDescription, ((Description)new DescriptionConverter().ConvertFromProvider(LongDescription)!).Value);
        Assert.Throws<ArgumentException>(() => new Title(LongTitle));
        Assert.Throws<ArgumentException>(() => new Description(LongDescription));
    }

    [Fact]
    public void A_url_longer_than_the_input_limit_reads_back_unchanged()
    {
        Assert.Equal(LongUrl, ((Url)new UrlConverter().ConvertFromProvider(LongUrl)!).Value);
        Assert.False(Url.TryCreate(LongUrl, out _));
    }

    // ===== A real round trip: read, save another column, read again =====

    [Fact]
    public async Task Rows_written_by_1_1_x_read_and_save_without_change()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<ArchiveContext>().UseSqlite(connection).Options;

        // SQLite TEXT has no width, like a column configured wider than the default or a JSON column.
        await using (var db = new ArchiveContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO \"Records\" (\"Currency\", \"Title\", \"Description\", \"Link\", \"Note\") VALUES ({"GBX"}, {LongTitle}, {LongDescription}, {LongUrl}, {"old"})");
        }

        await using (var db = new ArchiveContext(options))
        {
            var record = await db.Records.SingleAsync();
            Assert.Equal("GBX", record.Currency.Code);
            Assert.Equal(LongTitle, record.Title.Value);
            Assert.Equal(LongDescription, record.Description.Value);
            Assert.Equal(LongUrl, record.Link.Value);

            record.Note = "new";
            db.Update(record);                                   // every column written back
            await db.SaveChangesAsync();
        }

        await using (var db = new ArchiveContext(options))
        {
            var raw = await db.Database
                .SqlQuery<RawRecord>($"SELECT \"Currency\", \"Title\", \"Description\", \"Link\", \"Note\" FROM \"Records\"")
                .SingleAsync();
            Assert.Equal(new RawRecord("GBX", LongTitle, LongDescription, LongUrl, "new"), raw);
        }
    }

    public sealed record RawRecord(string Currency, string Title, string Description, string Link, string Note);

    public class Record
    {
        public int Id { get; set; }
        public Currency Currency { get; set; }
        public Title Title { get; set; }
        public Description Description { get; set; }
        public Url Link { get; set; }
        public string Note { get; set; } = "";
    }

    public class ArchiveContext(DbContextOptions<ArchiveContext> options) : DatabaseContextBase<ArchiveContext>(options)
    {
        public DbSet<Record> Records => Set<Record>();
    }
}
