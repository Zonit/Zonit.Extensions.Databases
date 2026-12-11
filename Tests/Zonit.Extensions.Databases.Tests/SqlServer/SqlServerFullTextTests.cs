using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.PostgreSql;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests.SqlServer;

/// <summary>
/// The SQL Server full-text SQL, without a server (LocalDB has no full-text search).
/// </summary>
public sealed class SqlServerFullTextTests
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
