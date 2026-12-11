using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>AddDbOptionsSqlServer</c> (called by <c>AddDbSqlServer</c>) builds no service provider during registration and
/// reads the <c>Database</c> section when the options are used; a missing section still stops startup with
/// <see cref="DatabaseException"/>. <c>AddDbSqlServer</c> leaves EF Core's logging configuration to the application.
/// </summary>
public class DatabaseOptionsRegistrationTests
{
    private const string MissingSection = "Database configuration section not found.";

    [Fact]
    public void Registration_ResolvesNoService()
    {
        var resolved = 0;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(_ =>
        {
            resolved++;
            return Configuration(("Database:Server", "server"));
        });

        services.AddDbOptionsSqlServer();
        services.AddDbSqlServer<BlogDbContext>();

        Assert.Equal(0, resolved);
    }

    [Fact]
    public void ConfigurationRegisteredAfterwards_IsBound()
    {
        var services = new ServiceCollection();
        services.AddDbOptionsSqlServer();
        services.AddSingleton<IConfiguration>(Configuration(("Database:Server", "server"), ("Database:Name", "name")));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        Assert.Equal("server", options.Server);
        Assert.Equal("name", options.Name);
    }

    [Fact]
    public void MissingSection_ThrowsWhenTheOptionsAreUsed()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Configuration(("Other:Key", "value")));
        services.AddDbSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();

        var options = Assert.Throws<DatabaseException>(() => provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
        Assert.Equal(MissingSection, options.Message);

        // First database use, for example seeding before app.Run().
        var context = Assert.Throws<DatabaseException>(
            () => provider.GetRequiredService<IDbContextFactory<BlogDbContext>>().CreateDbContext());
        Assert.Equal(MissingSection, context.Message);
    }

    [Fact]
    public void MissingConfiguration_ThrowsWhenTheOptionsAreUsed()
    {
        var services = new ServiceCollection();
        services.AddDbOptionsSqlServer();

        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<DatabaseException>(() => provider.GetRequiredService<IOptions<DatabaseOptions>>().Value);
        Assert.Equal(MissingSection, exception.Message);
    }

    [Fact]
    public async Task MissingSection_StopsHostStart()
    {
        // HostApplicationBuilder registers IConfiguration with a factory, as WebApplicationBuilder does.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddDbOptionsSqlServer();
        builder.Services.AddSingleton<StartedProbe>();
        builder.Services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<StartedProbe>());

        using var host = builder.Build();

        var exception = await Assert.ThrowsAsync<DatabaseException>(() => host.StartAsync());
        Assert.Equal(MissingSection, exception.Message);
        Assert.False(host.Services.GetRequiredService<StartedProbe>().Started);
    }

    [Fact]
    public async Task Section_IsBoundWhenTheHostStarts()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection([new("Database:Server", "server")]);
        builder.Services.AddDbOptionsSqlServer();

        using var host = builder.Build();
        await host.StartAsync();

        Assert.Equal("server", host.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.Server);
        await host.StopAsync();
    }

    [Fact]
    public void AddDbContextSqlServer_Alone_ConnectsWithTheDatabaseSection()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Configuration(("Database:Server", "db.local"), ("Database:Name", "Shop")));
        services.AddDbContextSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();
        using var context = provider.GetRequiredService<IDbContextFactory<BlogDbContext>>().CreateDbContext();
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(context.Database.GetConnectionString());

        Assert.Equal(("db.local", "Shop"), (connection.DataSource, connection.InitialCatalog));
        Assert.Null(provider.GetService<Zonit.Extensions.Databases.SqlServer.RepositoryContext<BlogDbContext>>());
    }

    [Fact]
    public void AddDbSqlServer_LeavesEfCommandLoggingToTheApplication()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(Configuration(("Database:Server", "server")));
        services.AddDbSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();
        var rules = provider.GetRequiredService<IOptions<LoggerFilterOptions>>().Value.Rules;

        Assert.DoesNotContain(rules, rule => rule.CategoryName == "Microsoft.EntityFrameworkCore.Database.Command");
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(value => new KeyValuePair<string, string?>(value.Key, value.Value)))
            .Build();

    /// <summary>
    /// Records whether the host got as far as starting hosted services.
    /// </summary>
    private sealed class StartedProbe : IHostedService
    {
        public bool Started { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
