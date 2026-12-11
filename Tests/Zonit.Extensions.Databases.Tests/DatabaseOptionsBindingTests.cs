using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>AddDbOptionsSqlServer</c> binds every <see cref="SqlServerDatabaseOptions"/> property, init-only ones included,
/// and <see cref="DatabaseOptions"/> from the same section. The core project binds configuration with the source
/// generator, which would intercept a plain Bind call too.
/// </summary>
public class DatabaseOptionsBindingTests
{
    [Fact]
    public void AddDbOptionsSqlServer_BindsEveryProperty()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Raw"] = "Server=raw;Database=raw",
                ["Database:Server"] = "db.example.com",
                ["Database:Port"] = "1444",
                ["Database:Name"] = "Shop",
                ["Database:User"] = "app",
                ["Database:Password"] = "secret",
                ["Database:Parameters"] = "Encrypt=True",
                ["Database:CompatibilityLevel"] = "150",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddDbOptionsSqlServer();

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<SqlServerDatabaseOptions>>().Value;

        Assert.Equal("Server=raw;Database=raw", options.Raw);
        Assert.Equal("db.example.com", options.Server);
        Assert.Equal(1444, options.Port);
        Assert.Equal("Shop", options.Name);
        Assert.Equal("app", options.User);
        Assert.Equal("secret", options.Password);
        Assert.Equal("Encrypt=True", options.Parameters);
        Assert.Equal(150, options.CompatibilityLevel);

        var shared = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        Assert.Equal("db.example.com", shared.Server);
        Assert.Equal(1444, shared.Port);
    }

    [Fact]
    public void AddDbOptionsSqlServer_PortUnset_IsNull()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Server"] = "db" })
            .Build());
        services.AddDbOptionsSqlServer();

        using var provider = services.BuildServiceProvider();

        Assert.Null(provider.GetRequiredService<IOptions<SqlServerDatabaseOptions>>().Value.Port);
    }
}
