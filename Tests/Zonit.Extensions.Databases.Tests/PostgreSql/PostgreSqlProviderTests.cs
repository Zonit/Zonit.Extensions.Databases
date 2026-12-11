using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.Migrations;
using Zonit.Extensions.Databases.PostgreSql;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests.PostgreSql;

/// <summary>
/// The PostgreSQL provider without a server: options, the connection string, the model and the SQL it sends.
/// <see cref="PostgreSqlIntegrationTests"/> runs the same against a real server.
/// </summary>
public sealed class PostgreSqlProviderTests
{
    private const string Offline = "Host=offline.invalid;Database=Shop";

    // === Connection string ===

    [Fact]
    public void ToPostgreSqlConnectionString_BuildsEveryPart()
    {
        var options = new DatabaseOptions
        {
            Server = "db.example.com",
            Port = 5433,
            Name = "Shop",
            User = "app",
            Password = "p;a'ss=\"word",
            Parameters = "SSL Mode=Require;Timeout=30",
        };

        var builder = new NpgsqlConnectionStringBuilder(options.ToPostgreSqlConnectionString());

        Assert.Equal("db.example.com", builder.Host);
        Assert.Equal(5433, builder.Port);
        Assert.Equal("Shop", builder.Database);
        Assert.Equal("app", builder.Username);
        Assert.Equal("p;a'ss=\"word", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
        Assert.Equal(30, builder.Timeout);
    }

    [Fact]
    public void ToPostgreSqlConnectionString_NoPort_UsesTheDefault_AndParametersWin()
    {
        var options = new DatabaseOptions { Server = "db", Name = "Shop", Parameters = "Database=Other" };

        var builder = new NpgsqlConnectionStringBuilder(options.ToPostgreSqlConnectionString());

        Assert.Equal(NpgsqlConnection.DefaultPort, builder.Port);
        Assert.DoesNotContain("Port", options.ToPostgreSqlConnectionString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Other", builder.Database);
    }

    [Fact]
    public void ToPostgreSqlConnectionString_Raw_IsReturnedUnchanged()
        => Assert.Equal("Host=raw;Database=raw", new DatabaseOptions { Raw = "Host=raw;Database=raw", Server = "ignored" }.ToPostgreSqlConnectionString());

    [Fact]
    public void ToPostgreSqlConnectionString_UnknownKeyword_Throws()
        => Assert.Throws<ArgumentException>(() => new DatabaseOptions { Server = "db", Parameters = "Nonsense=1" }.ToPostgreSqlConnectionString());

    // === Options ===

    [Fact]
    public void AddDbOptionsPostgreSql_BindsTheFullTextConfiguration_AndLeavesPortUnset()
    {
        using var provider = Services(new() { ["Database:Server"] = "db", ["Database:FullTextConfiguration"] = "english" })
            .AddDbOptionsPostgreSql()
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<PostgreSqlDatabaseOptions>>().Value;

        Assert.Equal("english", options.FullTextConfiguration);
        Assert.Null(options.Port);
        Assert.Equal("db", provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.Server);
    }

    [Fact]
    public void FullTextConfiguration_DefaultsToSimple_AndAContextSectionOverridesIt()
    {
        var services = Services(new()
        {
            ["Database:Raw"] = Offline,
            [$"Database:Contexts:{nameof(OtherContext)}:FullTextConfiguration"] = "english",
        });
        services.AddDbPostgreSql<ArticleContext>(migration => migration.AutoMigrate = false);
        services.AddDbPostgreSql<OtherContext>(migration => migration.AutoMigrate = false);
        using var provider = services.BuildServiceProvider();

        Assert.Equal("simple", ConfigurationOf<ArticleContext>(provider));
        Assert.Equal("english", ConfigurationOf<OtherContext>(provider));
    }

    [Fact]
    public void AddDbPostgreSql_UsesNpgsql_WithTheConnectionAndTheMigrationGate()
    {
        var services = Services(new() { ["Database:Server"] = "db.local", ["Database:Port"] = "6432", ["Database:Name"] = "Shop" });
        services.AddDbPostgreSql<ArticleContext>(migration => migration.AutoMigrate = false, npgsql => npgsql.CommandTimeout(45));
        using var provider = services.BuildServiceProvider();

        using var context = provider.GetRequiredService<IDbContextFactory<ArticleContext>>().CreateDbContext();
        var connection = new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", context.Database.ProviderName);
        Assert.Equal(("db.local", 6432, "Shop"), (connection.Host, connection.Port, connection.Database));
        Assert.Equal(45, context.Database.GetCommandTimeout());
        Assert.Contains(
            context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()!.Interceptors!,
            i => i.GetType().Name.StartsWith("MigrationGateInterceptor", StringComparison.Ordinal));
        Assert.NotNull(provider.GetService<RepositoryContext<ArticleContext>>());
    }

    [Theory]
    [InlineData("Host=db;Database=Shop", "Host=DB;Port=5432;Database=shop", true)]
    [InlineData("Host=db;Database=Shop", "Host=db;Port=5433;Database=Shop", false)]
    [InlineData("Host=db;Port=5433;Database=Shop", "Server=db;Port=5433;Database=Shop", true)]
    [InlineData("Host=db;Database=Shop", "Host=db;Database=Market", false)]
    public void DatabaseKey_PostgreSqlConnectionStrings(string first, string second, bool same)
        => Assert.Equal(same, DatabaseKey.FromConnectionString(first) == DatabaseKey.FromConnectionString(second));

    // === Model ===

    [Fact]
    public void ValueObjects_HaveTheSameColumnsAsOnSqlServer()
    {
        using var context = Context<ArticleContext>();
        var script = context.Database.GenerateCreateScript();

        Assert.Contains("\"Ip\" character varying(45) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("\"Country\" character(2) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("\"Rate\" numeric(18,4) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("\"Key\" character varying(120) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("\"Title\" character varying(", script, StringComparison.Ordinal);
        Assert.Contains("\"DeletedAt\" timestamp with time zone", script, StringComparison.Ordinal);
    }

    [Fact]
    public void DatabaseContextBase_AppliesTheSoftDeleteFilter_AndIgnoresExtensionProperties()
    {
        using var context = Context<ArticleContext>();
        var article = context.Model.FindEntityType(typeof(Article))!;

        Assert.NotEmpty(article.GetDeclaredQueryFilters());
        Assert.Null(article.FindProperty(nameof(Article.Extension)));
    }

    [Fact]
    public void Prefix_NamesTheTablesInTheSchema()
    {
        using var context = Context<PrefixedContext>();
        var article = context.Model.FindEntityType(typeof(Article))!;

        Assert.Equal("Shop", article.GetSchema());
        Assert.Equal("Blog.Article", article.GetTableName());
    }

    // === Full-text SQL ===

    [Fact]
    public async Task WhereFullText_IsWebSearchToTsQuery_WithTheContextConfiguration_AndTheTermAsAParameter()
    {
        var (repository, sql) = Repository();

        await repository.AsQuery().WhereFullText(a => a.Body, "cats -dogs").ToListAsync();

        Assert.Contains("to_tsvector('simple', a.\"Body\") @@ websearch_to_tsquery('simple', @", sql.Last, StringComparison.Ordinal);
        Assert.DoesNotContain("cats", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhereFreeText_IsPlainToTsQuery()
    {
        var (repository, sql) = Repository();

        await repository.AsQuery().WhereFreeText(a => a.Body, "cats dogs").ToListAsync();

        Assert.Contains("to_tsvector('simple', a.\"Body\") @@ plainto_tsquery('simple', @", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConfigurationPerCall_WinsOverTheContexts()
    {
        var (repository, sql) = Repository(new() { ["Database:FullTextConfiguration"] = "english" });

        await repository.AsQuery().WhereFullText(a => a.Body, "cats").ToListAsync();
        Assert.Contains("websearch_to_tsquery('english', @", sql.Last, StringComparison.Ordinal);

        await repository.AsQuery().Where(a => a.Id > 0).WhereFreeText(a => a.Body, "cats", "simple").ToListAsync();
        Assert.Contains("to_tsvector('simple', a.\"Body\") @@ plainto_tsquery('simple', @", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FullText_AfterInclude_AndInABulkStatement()
    {
        var (repository, sql) = Repository();

        await repository.Include(a => a.Tags).WhereFullText(a => a.Body, "cats", "english").ToListAsync();
        Assert.Contains("websearch_to_tsquery('english', @", sql.Last, StringComparison.Ordinal);

        await repository.AsQuery().WhereFullText(a => a.Body, "cats").DeleteRangeAsync();
        Assert.StartsWith("DELETE FROM", sql.Last.Split('\n').First(l => !l.StartsWith("--", StringComparison.Ordinal)).Trim(), StringComparison.Ordinal);
        Assert.Contains("websearch_to_tsquery('simple', @", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReadmeIndex_IndexesTheExpressionTheQueryFiltersOn()
    {
        using (var context = Context<IndexedContext>())
        {
            Assert.Contains("USING GIN (to_tsvector('english', \"Body\"))", context.Database.GenerateCreateScript(), StringComparison.Ordinal);
        }

        var (repository, sql) = Repository(new() { ["Database:FullTextConfiguration"] = "english" });
        await repository.AsQuery().WhereFullText(a => a.Body, "cats").ToListAsync();

        Assert.Contains("to_tsvector('english', a.\"Body\")", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoTerms_SendTheSameSql()
    {
        var (repository, sql) = Repository();

        await repository.AsQuery().WhereFullText(a => a.Body, "cats").ToListAsync();
        await repository.AsQuery().WhereFullText(a => a.Body, "dogs").ToListAsync();

        Assert.Equal(sql.Commands[0], sql.Commands[1]);
    }

    [Fact]
    public async Task Pages_NearTheStartSkipFromTheStart_NearTheEndFromTheEnd()
    {
        var (repository, sql) = Repository();
        sql.Count = 25;

        await repository.OrderBy(a => a.Body).ToPageAsync(1, 10);
        Assert.Contains("ORDER BY a.\"Body\", a.\"Id\"\nLIMIT @", sql.Last.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        await repository.OrderBy(a => a.Body).ToPageAsync(2, 10);
        Assert.Contains("ORDER BY a.\"Body\" DESC, a.\"Id\" DESC", sql.Last, StringComparison.Ordinal);
        Assert.Contains("OFFSET @", sql.Last, StringComparison.Ordinal);

        await repository.OrderBy(a => a.Body).ToLastPageAsync(10);
        Assert.Contains("ORDER BY a.\"Body\" DESC, a.\"Id\" DESC", sql.Last, StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", sql.Last, StringComparison.Ordinal);
    }

    [Fact]
    public void WhereFullTextWithAConfiguration_OnAQueryThatIsNotOurs_Throws()
    {
        var query = new Moq.Mock<IFilterableQuery<Article>>().Object;

        Assert.Throws<NotSupportedException>(() => query.WhereFullText(a => a.Body, "cats", "english"));
    }

    [Fact]
    public void AddDbContextPostgreSql_Alone_ConnectsWithTheDatabaseSection()
    {
        var services = Services(new() { ["Database:Server"] = "db.local", ["Database:Name"] = "Shop" });
        services.AddDbContextPostgreSql<ArticleContext>();
        using var provider = services.BuildServiceProvider();

        using var context = provider.GetRequiredService<IDbContextFactory<ArticleContext>>().CreateDbContext();
        var connection = new NpgsqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal(("db.local", "Shop"), (connection.Host, connection.Database));
        Assert.Null(provider.GetService<RepositoryContext<ArticleContext>>());
    }

    // === Helpers ===

    private static ServiceCollection Services(Dictionary<string, string?> configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        return services;
    }

    private static string? ConfigurationOf<TContext>(IServiceProvider provider) where TContext : DbContext
    {
        using var context = provider.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContext();
        return context.GetService<IDbContextOptions>().FindExtension<FullTextOptionsExtension>()?.Configuration;
    }

    private static TContext Context<TContext>() where TContext : DbContext
    {
        var services = Services(new() { ["Database:Raw"] = Offline });
        services.AddDbPostgreSql<TContext>(migration => migration.AutoMigrate = false);
        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<TContext>>().CreateDbContext();
    }

    private static (IDatabaseRepository<Article> Repository, OfflineSql Sql) Repository(Dictionary<string, string?>? configuration = null)
    {
        var sql = new OfflineSql();
        var services = Services(new Dictionary<string, string?>(configuration ?? []) { ["Database:Raw"] = Offline });
        services.AddDbPostgreSql<ArticleContext>(
            migration => migration.AutoMigrate = false,
            configurePostgreSql: null,
            (_, options) => options.AddInterceptors(sql));
        var provider = services.BuildServiceProvider();

        return (new ArticleRepository(provider.GetRequiredService<IDbContextFactory<ArticleContext>>(), provider), sql);
    }

    // === Model ===

    public sealed class Article : ISoftDeletable
    {
        public int Id { get; set; }
        public string Body { get; set; } = "";
        public IpAddress Ip { get; set; }
        public Country Country { get; set; }
        public Percent Rate { get; set; }
        public Slug Key { get; set; }
        public Title Title { get; set; }
        public List<Tag> Tags { get; set; } = [];
        public DateTimeOffset? DeletedAt { get; set; }
        public Guid ExtensionId { get; set; }
        public ExtensionModel? Extension { get; set; }
    }

    public sealed class Tag
    {
        public int Id { get; set; }
        public int ArticleId { get; set; }
        public string Name { get; set; } = "";
    }

    // An X + XId pair whose type the application does not map: an extension, loaded with .Extension<T>().
    public sealed class ExtensionModel
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class ArticleContext(DbContextOptions<ArticleContext> options) : DatabaseContextBase<ArticleContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();
    }

    public sealed class OtherContext(DbContextOptions<OtherContext> options) : DatabaseContextBase<OtherContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();
    }

    public sealed class PrefixedContext(DbContextOptions<PrefixedContext> options) : DatabaseContextBase<PrefixedContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            Zonit.Extensions.Databases.PostgreSql.Extensions.ModelBuilderExtensions.SetPrefix(modelBuilder, "Shop", "Blog");
        }
    }

    public sealed class IndexedContext(DbContextOptions<IndexedContext> options) : DatabaseContextBase<IndexedContext>(options)
    {
        public DbSet<Article> Articles => Set<Article>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Article>().HasIndex(a => a.Body).HasMethod("GIN").IsTsVectorExpressionIndex("english");
            base.OnModelCreating(modelBuilder);
        }
    }

    private sealed class ArticleRepository(IDbContextFactory<ArticleContext> factory, IServiceProvider services)
        : PostgreSqlRepository<Article, ArticleContext>(factory, services);
}
