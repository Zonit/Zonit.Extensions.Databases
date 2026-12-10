using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <see cref="DatabaseOptions"/> → SQL Server connection string and provider options.
/// </summary>
public class SqlServerOptionsTests
{
    #region Connection string

    [Fact]
    public void ConnectionString_FromProperties()
    {
        var options = new DatabaseOptions
        {
            Server = "db.local",
            Name = "app",
            User = "sa",
            Password = "secret"
        };

        var builder = new SqlConnectionStringBuilder(options.ToSqlServerConnectionString());

        Assert.Equal("db.local", builder.DataSource);
        Assert.Equal("app", builder.InitialCatalog);
        Assert.Equal("sa", builder.UserID);
        Assert.Equal("secret", builder.Password);
    }

    [Fact]
    public void ConnectionString_PasswordWithSeparators_IsQuoted()
    {
        const string password = "p;a=s's\"word";
        var options = new DatabaseOptions { Server = "db.local", Name = "app", User = "sa", Password = password };

        var builder = new SqlConnectionStringBuilder(options.ToSqlServerConnectionString());

        Assert.Equal(password, builder.Password);
        Assert.Equal("app", builder.InitialCatalog);
    }

    [Theory]
    [InlineData("db.local", 1433, "db.local")]
    [InlineData("db.local", 1444, "db.local,1444")]
    [InlineData("db.local,1500", 1444, "db.local,1500")]
    [InlineData(@"(localdb)\mssqllocaldb", 1433, @"(localdb)\mssqllocaldb")]
    [InlineData(@"db.local\SQLEXPRESS", 1444, @"db.local\SQLEXPRESS,1444")]
    public void ConnectionString_Port(string server, int port, string expectedDataSource)
    {
        var options = new DatabaseOptions { Server = server, Port = port, Name = "app" };

        var builder = new SqlConnectionStringBuilder(options.ToSqlServerConnectionString());

        Assert.Equal(expectedDataSource, builder.DataSource);
    }

    [Fact]
    public void ConnectionString_Raw_WinsOverEverythingElse()
    {
        const string raw = "Server=raw.local;Database=raw;Integrated Security=True";
        var options = new DatabaseOptions
        {
            Raw = raw,
            Server = "db.local",
            Port = 1444,
            Name = "app",
            User = "sa",
            Password = "secret",
            Parameters = "Encrypt=False"
        };

        Assert.Equal(raw, options.ToSqlServerConnectionString());
    }

    [Fact]
    public void ConnectionString_Parameters_AreKeptAndOverrideProperties()
    {
        var options = new DatabaseOptions
        {
            Server = "db.local",
            Name = "app",
            User = "sa",
            Password = "secret",
            Parameters = "Encrypt=True;TrustServerCertificate=True;MultipleActiveResultSets=true;Database=other;"
        };

        var builder = new SqlConnectionStringBuilder(options.ToSqlServerConnectionString());

        Assert.True(builder.TrustServerCertificate);
        Assert.True(builder.MultipleActiveResultSets);
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, builder.Encrypt);
        Assert.Equal("other", builder.InitialCatalog);
    }

    [Fact]
    public void ConnectionString_EmptyUser_IsNotWritten()
    {
        var options = new DatabaseOptions
        {
            Server = "db.local",
            Name = "app",
            Parameters = "Integrated Security=True"
        };

        var connectionString = options.ToSqlServerConnectionString();
        var builder = new SqlConnectionStringBuilder(connectionString);

        Assert.DoesNotContain("User ID", connectionString, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Password", connectionString, StringComparison.OrdinalIgnoreCase);
        Assert.True(builder.IntegratedSecurity);
    }

    [Fact]
    public void ConnectionString_UnknownParameter_Throws()
    {
        var options = new DatabaseOptions { Server = "db.local", Parameters = "NotAKeyword=1" };

        Assert.Throws<ArgumentException>(() => options.ToSqlServerConnectionString());
    }

    #endregion

    #region Registration

    public class Measure
    {
        public Guid Id { get; set; }
        public int A { get; set; }
        public int B { get; set; }
    }

    public class MeasureContext(DbContextOptions<MeasureContext> options) : DbContext(options)
    {
        public DbSet<Measure> Measures => Set<Measure>();
    }

    private static MeasureContext CreateContext(
        Dictionary<string, string?> database,
        Action<Microsoft.EntityFrameworkCore.Infrastructure.SqlServerDbContextOptionsBuilder>? configureSqlServer = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(database.ToDictionary(kv => $"Database:{kv.Key}", kv => kv.Value))
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddDbSqlServer<MeasureContext>(migration => migration.AutoMigrate = false, configureSqlServer);

        return services.BuildServiceProvider()
            .GetRequiredService<IDbContextFactory<MeasureContext>>()
            .CreateDbContext();
    }

    // Math.Max is translated to GREATEST from compatibility level 160 (SQL Server 2022) and to a CASE expression below it.
    // ToQueryString does not open a connection.
    private static string MaxQuery(MeasureContext context)
        => context.Measures.Select(m => Math.Max(m.A, m.B)).ToQueryString();

    [Fact]
    public void Registration_UsesBuiltConnectionString()
    {
        using var context = CreateContext(new()
        {
            ["Server"] = "db.local",
            ["Port"] = "1444",
            ["Name"] = "app",
            ["User"] = "sa",
            ["Password"] = "p;w",
            ["Parameters"] = "Encrypt=False"
        });

        var builder = new SqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal("db.local,1444", builder.DataSource);
        Assert.Equal("app", builder.InitialCatalog);
        Assert.Equal("p;w", builder.Password);
        Assert.Equal(SqlConnectionEncryptOption.Optional, builder.Encrypt);
    }

    [Fact]
    public void Registration_Raw()
    {
        using var context = CreateContext(new()
        {
            ["Raw"] = "Server=raw.local;Database=raw;Integrated Security=True",
            ["Server"] = "ignored"
        });

        // EF Core normalizes the keywords, so compare the parsed values.
        var builder = new SqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal("raw.local", builder.DataSource);
        Assert.Equal("raw", builder.InitialCatalog);
        Assert.True(builder.IntegratedSecurity);
    }

    [Fact]
    public void Registration_WithoutCompatibilityLevel_UsesEfDefault160()
    {
        using var context = CreateContext(new() { ["Server"] = "db.local", ["Name"] = "app" });

        Assert.Contains("GREATEST", MaxQuery(context));
    }

    [Fact]
    public void Registration_CompatibilityLevelFromConfiguration()
    {
        using var context = CreateContext(new()
        {
            ["Server"] = "db.local",
            ["Name"] = "app",
            ["CompatibilityLevel"] = "150"
        });

        Assert.DoesNotContain("GREATEST", MaxQuery(context));
    }

    [Fact]
    public void Registration_ConfigureSqlServer_RunsAfterDatabaseOptions()
    {
        using var context = CreateContext(
            new() { ["Server"] = "db.local", ["Name"] = "app", ["CompatibilityLevel"] = "160" },
            sql => sql.UseCompatibilityLevel(150));

        Assert.DoesNotContain("GREATEST", MaxQuery(context));
    }

    #endregion
}
