using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>AddDbOptionsSqlServer</c> binds every <see cref="DatabaseOptions"/> property, init-only ones included. The
/// SqlServer project binds configuration with the source generator, which intercepts this call too.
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
        var options = provider.GetRequiredService<IOptions<DatabaseOptions>>().Value;

        Assert.Equal("Server=raw;Database=raw", options.Raw);
        Assert.Equal("db.example.com", options.Server);
        Assert.Equal(1444, options.Port);
        Assert.Equal("Shop", options.Name);
        Assert.Equal("app", options.User);
        Assert.Equal("secret", options.Password);
        Assert.Equal("Encrypt=True", options.Parameters);
        Assert.Equal(150, options.CompatibilityLevel);
    }
}
