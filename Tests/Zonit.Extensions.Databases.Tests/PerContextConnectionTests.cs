using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Migrations;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// One connection per context (#31): the shared <c>Database</c> section with <c>Database:Contexts:{Name}</c> over it, and
/// the <see cref="DbContextOptionsBuilder"/> hook.
/// </summary>
public class PerContextConnectionTests
{
    private static readonly Dictionary<string, string?> Shared = new()
    {
        ["Database:Server"] = "db.local",
        ["Database:Name"] = "App",
        ["Database:User"] = "app",
        ["Database:Password"] = "secret",
    };

    [Fact]
    public void ContextSection_OverridesTheSharedSection_KeyByKey()
    {
        using var provider = Build(With(Shared, new() { ["Database:Contexts:SecondContext:Name"] = "Market" }));

        var first = Connection<FirstContext>(provider);
        var second = Connection<SecondContext>(provider);

        Assert.Equal("App", first.InitialCatalog);
        Assert.Equal("Market", second.InitialCatalog);

        // The keys the context section leaves out come from the shared section.
        Assert.Equal("db.local", second.DataSource);
        Assert.Equal("app", second.UserID);
        Assert.Equal("secret", second.Password);
    }

    [Fact]
    public void ContextsOnDifferentDatabases_MigrateInDifferentLanes()
    {
        using var provider = Build(With(Shared, new() { ["Database:Contexts:SecondContext:Name"] = "Market" }));

        Assert.NotEqual(DatabaseKey.Of(Options<FirstContext>(provider)), DatabaseKey.Of(Options<SecondContext>(provider)));
    }

    [Fact]
    public void WithoutAContextSection_EveryContextUsesTheSharedSection()
    {
        using var provider = Build(Shared);

        Assert.Equal(Connection<FirstContext>(provider).ConnectionString, Connection<SecondContext>(provider).ConnectionString);
        Assert.Equal(DatabaseKey.Of(Options<FirstContext>(provider)), DatabaseKey.Of(Options<SecondContext>(provider)));
    }

    [Fact]
    public void ContextRaw_WinsOverTheSharedSettings()
    {
        using var provider = Build(With(Shared, new() { ["Database:Contexts:SecondContext:Raw"] = "Server=other.local;Database=Other" }));

        var second = Connection<SecondContext>(provider);

        Assert.Equal("other.local", second.DataSource);
        Assert.Equal("Other", second.InitialCatalog);
        Assert.Equal("App", Connection<FirstContext>(provider).InitialCatalog);
    }

    [Fact]
    public void SharedRaw_AndAContextRaw_TheContextRawWins()
    {
        using var provider = Build(new()
        {
            ["Database:Raw"] = "Server=db.local;Database=App",
            ["Database:Contexts:SecondContext:Raw"] = "Server=db.local;Database=Market",
        });

        Assert.Equal("App", Connection<FirstContext>(provider).InitialCatalog);
        Assert.Equal("Market", Connection<SecondContext>(provider).InitialCatalog);
    }

    [Fact]
    public void SharedRaw_AndAContextName_IsAnError()
    {
        using var provider = Build(new()
        {
            ["Database:Raw"] = "Server=db.local;Database=App",
            ["Database:Contexts:SecondContext:Name"] = "Market",
        });

        // The shared Raw would win over Name, so the context would silently connect to App.
        var error = Assert.Throws<DatabaseException>(() => provider.GetRequiredService<IDbContextFactory<SecondContext>>().CreateDbContext());

        Assert.Contains("Database:Contexts:SecondContext", error.Message, StringComparison.Ordinal);
        Assert.Contains("Name", error.Message, StringComparison.Ordinal);
        Assert.Equal("App", Connection<FirstContext>(provider).InitialCatalog);
    }

    [Fact]
    public void SharedRaw_AndAContextCompatibilityLevel_IsAllowed()
    {
        using var provider = Build(new()
        {
            ["Database:Raw"] = "Server=db.local;Database=App",
            ["Database:Contexts:SecondContext:CompatibilityLevel"] = "150",
        });

        using var first = provider.GetRequiredService<IDbContextFactory<FirstContext>>().CreateDbContext();
        using var second = provider.GetRequiredService<IDbContextFactory<SecondContext>>().CreateDbContext();

        // Math.Max is GREATEST from compatibility level 160 (EF Core 11's default) and a CASE expression below it.
        Assert.Contains("GREATEST", first.Measures.Select(m => Math.Max(m.A, m.B)).ToQueryString(), StringComparison.Ordinal);
        Assert.DoesNotContain("GREATEST", second.Measures.Select(m => Math.Max(m.A, m.B)).ToQueryString(), StringComparison.Ordinal);
        Assert.Equal("App", new SqlConnectionStringBuilder(second.Database.GetConnectionString()).InitialCatalog);
    }

    [Fact]
    public void ConfigureContext_RunsLast_WithTheWholeOptionsBuilder()
    {
        var interceptor = new CountingInterceptor();

        var services = Services(Shared);
        services.AddDbSqlServer<FirstContext>(
            migration => migration.AutoMigrate = false,
            sql => sql.CommandTimeout(90),
            (serviceProvider, options) => options
                .AddInterceptors(interceptor)
                .UseSqlServer("Server=replaced.local;Database=Replaced"));

        using var provider = services.BuildServiceProvider();
        var options = Options<FirstContext>(provider);

        var interceptors = options.FindExtension<CoreOptionsExtension>()?.Interceptors ?? [];
        Assert.Contains(interceptor, interceptors);
        Assert.Contains(interceptors, i => i.GetType().Name.StartsWith("MigrationGateInterceptor", StringComparison.Ordinal));

        // Calling UseSqlServer again keeps the provider options set before it and replaces the connection.
        Assert.Equal(90, options.Extensions.OfType<RelationalOptionsExtension>().Single().CommandTimeout);
        Assert.Equal("Replaced", Connection<FirstContext>(provider).InitialCatalog);
        Assert.Equal(DatabaseKey.FromConnectionString("Server=replaced.local;Database=Replaced"), DatabaseKey.Of(options));
    }

    [Fact]
    public void ContextSection_GoesOverTheSharedOptions_IncludingCodeAndProviderSettings()
    {
        var services = Services(With(Shared, new()
        {
            ["Database:Port"] = "1444",
            ["Database:CompatibilityLevel"] = "150",
            ["Database:Contexts:SecondContext:Name"] = "Market",
        }));
        services.AddDbSqlServer<FirstContext>(migration => migration.AutoMigrate = false);
        services.AddDbSqlServer<SecondContext>(migration => migration.AutoMigrate = false);
        services.Configure<SqlServerDatabaseOptions>(options => options.Parameters = "Encrypt=False");

        using var provider = services.BuildServiceProvider();
        var shared = provider.GetRequiredService<IOptions<SqlServerDatabaseOptions>>().Value;
        var second = ContextDatabaseOptions.For<SqlServerDatabaseOptions>(provider, typeof(SecondContext));

        Assert.NotSame(shared, second);
        Assert.Equal("Market", second.Name);
        Assert.Equal(shared.Server, second.Server);
        Assert.Equal(1444, second.Port);
        Assert.Equal(150, second.CompatibilityLevel);
        Assert.Equal("Encrypt=False", second.Parameters);
        Assert.Equal("App", shared.Name);
    }

    // === Helpers ===

    private static Dictionary<string, string?> With(Dictionary<string, string?> values, Dictionary<string, string?> more)
        => values.Concat(more).ToDictionary(kv => kv.Key, kv => kv.Value);

    private static ServiceCollection Services(Dictionary<string, string?> configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        return services;
    }

    private static ServiceProvider Build(Dictionary<string, string?> configuration)
    {
        var services = Services(configuration);
        services.AddDbSqlServer<FirstContext>(migration => migration.AutoMigrate = false);
        services.AddDbSqlServer<SecondContext>(migration => migration.AutoMigrate = false);
        return services.BuildServiceProvider();
    }

    private static DbContextOptions Options<TContext>(IServiceProvider provider) where TContext : DbContext
    {
        using var scope = provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<DbContextOptions<TContext>>();
    }

    private static SqlConnectionStringBuilder Connection<TContext>(IServiceProvider provider) where TContext : DbContext
    {
        using var context = provider.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContext();
        return new SqlConnectionStringBuilder(context.Database.GetConnectionString());
    }

    // === Model ===

    public class Measure
    {
        public Guid Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
    }

    public class FirstContext(DbContextOptions<FirstContext> options) : DbContext(options)
    {
        public DbSet<Measure> Measures => Set<Measure>();
    }

    public class SecondContext(DbContextOptions<SecondContext> options) : DbContext(options)
    {
        public DbSet<Measure> Measures => Set<Measure>();
    }

    private sealed class CountingInterceptor : DbCommandInterceptor
    {
    }
}
