using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.PostgreSql;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests.SqlServer;

/// <summary>
/// The SQL the SQL Server provider sends, without a server: full-text search (LocalDB has none) and pages.
/// </summary>
public sealed class SqlServerSqlTests
{
    [Fact]
    public async Task WhereFullText_IsContains_WhereFreeText_IsFreeText_WithTheTermAsAParameter()
    {
        var (repository, sql) = Repository();

        await repository.AsQuery().WhereFullText(d => d.Body, "\"query store\"").ToListAsync();
        Assert.Contains("CONTAINS([d].[Body], @", sql.Last, StringComparison.Ordinal);
        Assert.DoesNotContain("query store", sql.Last, StringComparison.Ordinal);

        await repository.AsQuery().WhereFreeText(d => d.Body, "database tuning").ToListAsync();
        Assert.Contains("FREETEXT([d].[Body], @", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoTerms_SendTheSameSql()
    {
        var (repository, sql) = Repository();

        await repository.AsQuery().WhereFreeText(d => d.Body, "cats").ToListAsync();
        await repository.AsQuery().WhereFreeText(d => d.Body, "dogs").ToListAsync();

        Assert.Equal(sql.Commands[0], sql.Commands[1]);
    }

    [Fact]
    public async Task AConfigurationPerCall_IsNotSupported()
    {
        var (repository, _) = Repository();

        var error = await Assert.ThrowsAsync<NotSupportedException>(
            () => repository.AsQuery().WhereFullText(d => d.Body, "cats", "english").ToListAsync());

        Assert.Contains("SQL Server", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pages_NearTheStartSkipFromTheStart_NearTheEndFromTheEnd()
    {
        var (repository, sql) = Repository();
        sql.Count = 25;

        await repository.OrderBy(d => d.Body).ToPageAsync(1, 10);
        Assert.StartsWith("SELECT COUNT(*)", sql.Commands[^2], StringComparison.Ordinal);
        Assert.Contains("SELECT TOP(@", sql.Last, StringComparison.Ordinal);
        Assert.Contains("ORDER BY [d].[Body], [d].[Id]", sql.Last, StringComparison.Ordinal);

        await repository.OrderBy(d => d.Body).ToPageAsync(2, 10);
        Assert.Contains("ORDER BY [d].[Body] DESC, [d].[Id] DESC", sql.Last, StringComparison.Ordinal);
        Assert.Contains("OFFSET @", sql.Last, StringComparison.Ordinal);

        await repository.OrderBy(d => d.Body).ToLastPageAsync(10);
        Assert.Contains("SELECT TOP(@", sql.Last, StringComparison.Ordinal);
        Assert.Contains("ORDER BY [d].[Body] DESC, [d].[Id] DESC", sql.Last, StringComparison.Ordinal);
    }

    private static (IDatabaseRepository<Document> Repository, OfflineSql Sql) Repository()
    {
        var sql = new OfflineSql();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Raw"] = "Server=offline.invalid;Database=Shop" })
            .Build());
        services.AddDbSqlServer<DocumentContext>(
            migration => migration.AutoMigrate = false,
            configureSqlServer: null,
            (_, options) => options.AddInterceptors(sql));
        var provider = services.BuildServiceProvider();

        return (new DocumentRepository(provider.GetRequiredService<IDbContextFactory<DocumentContext>>(), provider), sql);
    }

    public sealed class Document
    {
        public int Id { get; set; }
        public string Body { get; set; } = "";
    }

    public sealed class DocumentContext(DbContextOptions<DocumentContext> options)
        : Zonit.Extensions.Databases.SqlServer.DatabaseContextBase<DocumentContext>(options)
    {
        public DbSet<Document> Documents => Set<Document>();
    }

    private sealed class DocumentRepository(IDbContextFactory<DocumentContext> factory, IServiceProvider services)
        : SqlServerRepository<Document, DocumentContext>(factory, services);
}
