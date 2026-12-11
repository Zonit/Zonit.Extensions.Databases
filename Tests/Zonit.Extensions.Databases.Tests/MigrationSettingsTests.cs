using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Which migration mode a context gets: per-context value &gt; global value (configuration &gt; code) &gt; built-in
/// default (<see cref="MigrationMode.Gated"/>), whatever the registration order. Resolved through
/// <c>AddDbSqlServer</c>, as a plugin registers its context.
/// </summary>
public class MigrationSettingsTests
{
    private const string MigrationsNamespace = "Zonit.Extensions.Databases.Migrations.";

    [Fact]
    public void BuiltInDefault_IsGated()
    {
        Assert.Equal(MigrationMode.Gated, ResolvedMode(services => services.AddDbSqlServer<BlogDbContext>()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Global_BeatsBuiltIn(bool globalFirst)
    {
        var mode = ResolvedMode(services => Register(
            services,
            globalFirst,
            global: s => s.ConfigureDatabaseMigrations(o => o.Mode = MigrationMode.Blocking),
            context: s => s.AddDbSqlServer<BlogDbContext>()));

        Assert.Equal(MigrationMode.Blocking, mode);
    }

    [Fact]
    public void Global_FromConfiguration_BeatsBuiltIn()
    {
        var mode = ResolvedMode(
            services => services.AddDbSqlServer<BlogDbContext>(),
            new() { ["Database:Migrations:Mode"] = "background" });

        Assert.Equal(MigrationMode.Background, mode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Global_FromConfiguration_BeatsGlobalFromCode(bool codeFirst)
    {
        var mode = ResolvedMode(
            services => Register(
                services,
                codeFirst,
                global: s => s.ConfigureDatabaseMigrations(o => o.Mode = MigrationMode.Blocking),
                context: s => s.AddDbSqlServer<BlogDbContext>()),
            new() { ["Database:Migrations:Mode"] = "Background" });

        Assert.Equal(MigrationMode.Background, mode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PerContext_BeatsGlobal(bool globalFirst)
    {
        var mode = ResolvedMode(
            services => Register(
                services,
                globalFirst,
                global: s => s.ConfigureDatabaseMigrations(o => o.Mode = MigrationMode.Background),
                context: s => s.AddDbSqlServer<BlogDbContext>(o => o.Mode = MigrationMode.Blocking)),
            new() { ["Database:Migrations:Mode"] = "Gated" });

        Assert.Equal(MigrationMode.Blocking, mode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GlobalAutoMigrateFalse_DisablesMigration_UnlessTheContextSetsTrue(bool globalFirst)
    {
        // Global Blocking makes the outcome visible: an active migration would get the Blocking service, a disabled
        // one gets the idle gate service.
        void Global(IServiceCollection s) => s.ConfigureDatabaseMigrations(o =>
        {
            o.AutoMigrate = false;
            o.Mode = MigrationMode.Blocking;
        });

        var disabled = ResolvedMode(services => Register(services, globalFirst, Global, s => s.AddDbSqlServer<BlogDbContext>()));
        var enabled = ResolvedMode(services => Register(services, globalFirst, Global, s => s.AddDbSqlServer<BlogDbContext>(o => o.AutoMigrate = true)));

        Assert.Equal(MigrationMode.Gated, disabled);
        Assert.Equal(MigrationMode.Blocking, enabled);
    }

    [Fact]
    public void GlobalAutoMigrate_FromConfiguration()
    {
        var mode = ResolvedMode(
            services => services.AddDbSqlServer<BlogDbContext>(o => o.Mode = MigrationMode.Blocking),
            new() { ["Database:Migrations:AutoMigrate"] = "false" });

        // AutoMigrate false wins over the per-context mode: nothing migrates (the idle gate service).
        Assert.Equal(MigrationMode.Gated, mode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PerContextAutoMigrateFalse_RegistersNoMigrationService(bool globalFirst)
    {
        var services = Services();
        Register(
            services,
            globalFirst,
            global: s => s.ConfigureDatabaseMigrations(o => o.AutoMigrate = true),
            context: s => s.AddDbSqlServer<BlogDbContext>(o => o.AutoMigrate = false));

        using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<IHostedService>());
    }

    [Theory]
    [InlineData("Database:Migrations:Mode", "Fast")]
    [InlineData("Database:Migrations:AutoMigrate", "sometimes")]
    public void InvalidConfigurationValue_FailsWhenTheHostResolvesTheMigrationService(string key, string value)
    {
        var services = Services(new() { [key] = value });
        services.AddDbSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();
        var exception = Assert.Throws<InvalidOperationException>(() => provider.GetServices<IHostedService>().ToList());
        Assert.Contains(key, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UndefinedModeInConfiguration_FailsValidationWhenTheHostResolvesTheMigrationService()
    {
        // "7" converts to MigrationMode, but is not one of its members.
        var services = Services(new() { ["Database:Migrations:Mode"] = "7" });
        services.AddDbSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();
        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetServices<IHostedService>().ToList());
        Assert.Equal(typeof(DatabaseMigrationOptions), exception.OptionsType);
        Assert.Equal("DatabaseMigrationOptions.Mode must be Gated, Blocking or Background, not 7.", Assert.Single(exception.Failures));
    }

    [Fact]
    public void UndefinedModeForAContext_FailsValidationWhenTheHostResolvesTheMigrationService()
    {
        var services = Services();
        services.AddDbSqlServer<BlogDbContext>(options => options.Mode = (MigrationMode)7);

        using var provider = services.BuildServiceProvider();
        var exception = Assert.Throws<OptionsValidationException>(() => provider.GetServices<IHostedService>().ToList());
        Assert.Equal(typeof(ContextMigrationOptions), exception.OptionsType);
        Assert.Equal(
            $"ContextMigrationOptions.Mode of {typeof(BlogDbContext).FullName} must be Gated, Blocking or Background, not 7.",
            Assert.Single(exception.Failures));
    }

    [Theory]
    [InlineData(" blocking ", "TRUE", MigrationMode.Blocking)]
    [InlineData("Background", "false", null)]
    public void ConfigurationValues_AreBoundCaseInsensitively(string mode, string autoMigrate, MigrationMode? expected)
    {
        var services = Services(new() { ["Database:Migrations:Mode"] = mode, ["Database:Migrations:AutoMigrate"] = autoMigrate });
        services.AddDbSqlServer<BlogDbContext>();

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<DatabaseMigrationOptions>>().CurrentValue;
        Assert.Equal(expected ?? MigrationMode.Background, options.Mode);
        Assert.Equal(expected is not null, options.AutoMigrate);
    }

    [Fact]
    public void AddDbMigration_AfterAddDbSqlServer_RegistersOneMigrationServicePerContext()
    {
        var services = Services();
        services.AddDbSqlServer<BlogDbContext>();
        services.AddDbMigration<BlogDbContext>(MigrationMode.Background);

        using var provider = services.BuildServiceProvider();

        // The later explicit value wins.
        var migration = Assert.Single(provider.GetServices<IHostedService>());
        Assert.Equal(MigrationMode.Background, ModeOf(migration));
    }

    // === Helpers ===

    private static void Register(
        IServiceCollection services,
        bool globalFirst,
        Action<IServiceCollection> global,
        Action<IServiceCollection> context)
    {
        if (globalFirst)
        {
            global(services);
            context(services);
        }
        else
        {
            context(services);
            global(services);
        }
    }

    private static ServiceCollection Services(Dictionary<string, string?>? configuration = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Server"] = "localhost",
            ["Database:Name"] = "example",
        };

        if (configuration is not null)
        {
            foreach (var (key, value) in configuration)
                values[key] = value;
        }

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        return services;
    }

    /// <summary>
    /// The mode of the migration service the host would start. A disabled migration reports
    /// <see cref="MigrationMode.Gated"/> (the idle gate service).
    /// </summary>
    private static MigrationMode ResolvedMode(Action<IServiceCollection> register, Dictionary<string, string?>? configuration = null)
    {
        var services = Services(configuration);
        register(services);

        using var provider = services.BuildServiceProvider();
        return ModeOf(Assert.Single(provider.GetServices<IHostedService>()));
    }

    private static MigrationMode ModeOf(IHostedService service)
        => service.GetType().GetGenericTypeDefinition().FullName switch
        {
            MigrationsNamespace + "GatedMigrationEvent`1" => MigrationMode.Gated,
            MigrationsNamespace + "BlockingMigrationEvent`1" => MigrationMode.Blocking,
            MigrationsBeforeStartWorkaround.MigrationEventTypeName => MigrationMode.Background,
            var name => throw new InvalidOperationException($"Unexpected hosted service {name}."),
        };
}
