using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.PostgreSql;

namespace Zonit.Extensions.Databases.Tests.PostgreSql;

/// <summary>
/// PostgreSQL behaviour the shared suite (<c>ProviderIntegrationTests</c>) does not cover: full-text search with text
/// search configurations. Skipped unless <see cref="PostgreSqlTestDatabase.ServerVariable"/> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgreSqlIntegrationTests
{
    [PostgreSqlFact]
    public async Task WhereFullText_Simple_MatchesWholeWords_AndAConfigurationPerCallStems()
    {
        using var database = new PostgreSqlTestDatabase();
        var repository = await SeedAsync(database);

        // simple lower-cases and does not stem: "cat" is not "cats".
        Assert.Equal([1], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "CATS")));
        Assert.Empty(await Ids(repository.AsQuery().WhereFullText(d => d.Body, "cat")));

        // english stems both sides: cats -> cat, running -> run.
        Assert.Equal([1], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "cat", "english")));
        Assert.Equal([1, 3], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "run", "english")));
    }

    [PostgreSqlFact]
    public async Task WhereFullText_TakesWebSearchSyntax_WhereFreeTextNeedsEveryWord()
    {
        using var database = new PostgreSqlTestDatabase();
        var repository = await SeedAsync(database);

        Assert.Equal([2], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "dogs -cats")));
        Assert.Equal([1, 2], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "cats or dogs")));
        Assert.Equal([2], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "\"dogs bark\"")));
        Assert.Equal([1], await Ids(repository.AsQuery().WhereFreeText(d => d.Body, "cats running")));
        Assert.Empty(await Ids(repository.AsQuery().WhereFreeText(d => d.Body, "cats bark")));
    }

    [PostgreSqlFact]
    public async Task TheContextConfiguration_ComesFromTheDatabaseSection()
    {
        using var database = new PostgreSqlTestDatabase();
        var repository = await SeedAsync(database, new() { ["Database:FullTextConfiguration"] = "english" });

        Assert.Equal([1], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "cat")));
        Assert.Equal([1, 3], await Ids(repository.AsQuery().WhereFreeText(d => d.Body, "runs")));
    }

    [PostgreSqlFact]
    public async Task AnExpressionIndex_OnTheSameConfiguration_IsUsed()
    {
        using var database = new PostgreSqlTestDatabase();
        var explain = new ExplainInterceptor();
        var repository = await SeedAsync(database, new() { ["Database:FullTextConfiguration"] = "english" }, explain);
        database.Scalar<int>("CREATE INDEX ix_documents_body ON \"Documents\" USING GIN (to_tsvector('english', \"Body\")); SELECT 1");

        // The configuration is a literal in the SQL, so the condition is the indexed expression.
        Assert.Equal([1], await Ids(repository.AsQuery().WhereFullText(d => d.Body, "cat")));
        Assert.Contains("ix_documents_body", explain.Plan, StringComparison.Ordinal);
    }

    // === Helpers ===

    private static async Task<List<int>> Ids(IFilterableQuery<Document> query)
        => [.. (await query.OrderBy(d => d.Id).ToListAsync()).Select(d => d.Id)];

    private static async Task<IDatabaseRepository<Document>> SeedAsync(
        PostgreSqlTestDatabase database,
        Dictionary<string, string?>? settings = null,
        IInterceptor? interceptor = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(settings ?? []) { ["Database:Raw"] = database.ConnectionString })
            .Build());
        services.AddDbPostgreSql<DocumentContext>(
            migration => migration.AutoMigrate = false,
            configurePostgreSql: null,
            (_, options) =>
            {
                if (interceptor is not null)
                    options.AddInterceptors(interceptor);
            });
        var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<DocumentContext>>();

        await using var db = await factory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();
        db.Documents.AddRange(
            new Document { Id = 1, Body = "The cats are running home" },
            new Document { Id = 2, Body = "Dogs bark at night" },
            new Document { Id = 3, Body = "She runs every morning" });
        await db.SaveChangesAsync();

        return new DocumentRepository(factory, provider);
    }

    public sealed class Document
    {
        public int Id { get; set; }
        public string Body { get; set; } = "";
    }

    public sealed class DocumentContext(DbContextOptions<DocumentContext> options) : DatabaseContextBase<DocumentContext>(options)
    {
        public DbSet<Document> Documents => Set<Document>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Document>().ToTable("Documents").Property(d => d.Id).ValueGeneratedNever();
            base.OnModelCreating(modelBuilder);
        }
    }

    /// <summary>
    /// Records the plan of each query on the documents, with sequential scans off so a usable index is taken.
    /// </summary>
    private sealed class ExplainInterceptor : DbCommandInterceptor
    {
        public string Plan { get; private set; } = "";

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("to_tsvector", StringComparison.Ordinal))
            {
                await using var explain = ((NpgsqlCommand)command).Clone();
                explain.CommandText = "SET enable_seqscan = off; EXPLAIN " + command.CommandText;
                await using var reader = await explain.ExecuteReaderAsync(cancellationToken);
                var lines = new List<string>();
                do
                {
                    // The SET returns no columns; the EXPLAIN returns one row per plan line.
                    if (reader.FieldCount > 0)
                    {
                        while (await reader.ReadAsync(cancellationToken))
                            lines.Add(reader.GetString(0));
                    }
                }
                while (await reader.NextResultAsync(cancellationToken));
                Plan = string.Join("\n", lines);
            }

            return result;
        }
    }

    private sealed class DocumentRepository(IDbContextFactory<DocumentContext> factory, IServiceProvider services)
        : PostgreSqlRepository<Document, DocumentContext>(factory, services);
}

/// <summary>
/// A test that needs a real PostgreSQL server: skipped unless <see cref="PostgreSqlTestDatabase.ServerVariable"/> is set.
/// </summary>
public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (PostgreSqlTestDatabase.Server is null)
            Skip = $"Set {PostgreSqlTestDatabase.ServerVariable} to a PostgreSQL connection string (without a database) to run it.";
    }
}
