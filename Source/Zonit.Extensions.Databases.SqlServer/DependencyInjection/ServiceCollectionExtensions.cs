using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Zonit.Extensions.Databases.SqlServer.Backgrounds;
using Zonit.Extensions.Databases.SqlServer.Migrations;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases;

namespace Zonit.Extensions;

/// <summary>
/// Startup-migration settings of one context, passed to <c>AddDbSqlServer&lt;TContext&gt;(options =&gt; ...)</c>.
/// </summary>
/// <remarks>
/// For each setting, a value set here wins over the global <see cref="DatabaseMigrationOptions"/> (set with
/// <see cref="ServiceCollectionExtensions.ConfigureDatabaseMigrations"/> or in configuration under
/// <c>Database:Migrations</c>), which wins over the built-in default. The settings are resolved when the host starts,
/// so the order in which the host and the plugins register services does not matter. A setting left unset here
/// follows the global value.
/// </remarks>
public sealed class MigrationOptions
{
    private bool? _autoMigrate;

    /// <summary>
    /// Whether pending EF Core migrations of this context are applied on startup. When not set, the global
    /// <see cref="DatabaseMigrationOptions.AutoMigrate"/> applies (default: <see langword="true"/>).
    /// </summary>
    /// <remarks>
    /// Reading it returns the value set on this instance, or <see langword="true"/> when none was set.
    /// <see langword="false"/> registers no startup migration for the context at all.
    /// </remarks>
    public bool AutoMigrate
    {
        get => _autoMigrate ?? true;
        set => _autoMigrate = value;
    }

    /// <summary>
    /// How the migrations of this context are applied on startup. <see langword="null"/> (the default) follows the
    /// global <see cref="DatabaseMigrationOptions.Mode"/>, whose default is <see cref="MigrationMode.Gated"/>.
    /// </summary>
    /// <remarks>
    /// A value that is not a <see cref="MigrationMode"/> member fails validation
    /// (<see cref="Microsoft.Extensions.Options.OptionsValidationException"/>) when the host starts.
    /// </remarks>
    public MigrationMode? Mode { get; set; }

    /// <summary>
    /// <see cref="AutoMigrate"/> if it was set on this instance.
    /// </summary>
    internal bool? ExplicitAutoMigrate => _autoMigrate;
}

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds SQL Server database support with default options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbSqlServer<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbSqlServer<TContext>(options => { });

    /// <summary>
    /// Adds SQL Server database support with configurable migration options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbSqlServer<TContext>(
        this IServiceCollection services,
        Action<MigrationOptions> configureMigration) where TContext : DbContext
        => services.AddDbSqlServer<TContext>(configureMigration, configureSqlServer: null);

    /// <summary>
    /// Adds SQL Server database support with configurable migration options and SQL Server provider options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <param name="configureSqlServer">
    /// SQL Server provider configuration, for example <c>sql =&gt; sql.EnableRetryOnFailure()</c>,
    /// <c>sql.UseCompatibilityLevel(150)</c> or <c>sql.MigrationsAssembly("...")</c>. It runs after the options taken
    /// from <see cref="DatabaseOptions"/> (such as <see cref="DatabaseOptions.CompatibilityLevel"/>), so it wins over them.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbSqlServer<TContext>(
        this IServiceCollection services,
        Action<MigrationOptions> configureMigration,
        Action<SqlServerDbContextOptionsBuilder>? configureSqlServer) where TContext : DbContext
        => services.AddDbSqlServer<TContext>(configureMigration, configureSqlServer, configureContext: null);

    /// <summary>
    /// Adds SQL Server database support with configurable migration options, SQL Server provider options and the
    /// context's <see cref="DbContextOptionsBuilder"/>.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <param name="configureSqlServer">
    /// SQL Server provider configuration, for example <c>sql =&gt; sql.EnableRetryOnFailure()</c> or
    /// <c>sql.MigrationsHistoryTable("__EFMigrationsHistory", "market")</c>. It runs after the options taken from
    /// <see cref="DatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <param name="configureContext">
    /// Configuration of the context's options, for example <c>(services, options) =&gt; options.AddInterceptors(...)</c>.
    /// It runs last, after the SQL Server options and the startup-migration wiring.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// The connection comes from the shared <c>Database</c> section, with the context's own
    /// <c>Database:Contexts:{ContextTypeName}</c> section over it (see <see cref="AddDbContextSqlServer{TContext}(IServiceCollection, Action{SqlServerDbContextOptionsBuilder}?, Action{IServiceProvider, DbContextOptionsBuilder}?)"/>).
    /// </remarks>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbSqlServer<TContext>(
        this IServiceCollection services,
        Action<MigrationOptions> configureMigration,
        Action<SqlServerDbContextOptionsBuilder>? configureSqlServer,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureContext) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(configureMigration);

        var migrationOptions = new MigrationOptions();
        configureMigration(migrationOptions);

        services.AddDbOptionsSqlServer();
        services.AddDbContextSqlServer<TContext>(configureSqlServer, configureContext);

        // An explicit AutoMigrate = false wins over any global value, so it is final here and nothing is registered.
        if (migrationOptions.ExplicitAutoMigrate is not false)
        {
            services.AddDbMigrationSqlServerCore<TContext>(migrationOptions.Mode, migrationOptions.ExplicitAutoMigrate);
        }

        services.AddScoped<RepositoryContext<TContext>>();

        return services;
    }

    /// <summary>
    /// Binds <see cref="DatabaseOptions"/> to the <c>Database</c> section of the application's configuration.
    /// <c>AddDbSqlServer</c> calls it; call it yourself only when you register the contexts another way.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// <para>
    /// The section is read from the <see cref="IConfiguration"/> service when the options are first used, so no
    /// service provider is built during registration and the configuration may be registered before or after this call.
    /// </para>
    /// <para>
    /// When the section, or the configuration service, is missing, <see cref="DatabaseException"/>
    /// ("Database configuration section not found.") is thrown when the host starts, before any hosted service, or at the
    /// first database use if that comes first (for example seeding before <c>app.Run()</c>). Up to 1.1.4 this method
    /// threw it itself, after building a second service provider to read the configuration.
    /// </para>
    /// <para>
    /// Uses configuration binding, which requires dynamic code generation for AOT. Consider using manual configuration
    /// for full AOT compatibility.
    /// </para>
    /// </remarks>
    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    public static IServiceCollection AddDbOptionsSqlServer(this IServiceCollection services)
    {
        services.AddOptions<DatabaseOptions>()
            .Configure<IServiceProvider>(static (options, serviceProvider) =>
            {
                var databaseSection = serviceProvider.GetService<IConfiguration>()?.GetSection("Database");
                if (databaseSection is null || databaseSection.Exists() is false)
                    throw new DatabaseException("Database configuration section not found.");

                // The reflection-based binder on purpose. This project binds Database:Migrations with the
                // configuration-binding source generator, which would intercept a Bind call here too, and generated
                // binding does not set the init-only properties of DatabaseOptions on an existing instance (it leaves
                // them empty, without a warning). Interceptors replace invocations only, so a delegate is not
                // intercepted.
                Action<IConfiguration, object?> bind = ConfigurationBinder.Bind;
                bind(databaseSection, options);
            })
            // Resolves the options when the host starts, so a missing section stops startup as before.
            .ValidateOnStart();

        return services;
    }

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from <see cref="DatabaseOptions"/>.
    /// Its options include the <see cref="MigrationMode.Gated"/> wait
    /// (<see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>), which never waits unless the context has a
    /// gated startup migration.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextSqlServer<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbContextSqlServer<TContext>(configureSqlServer: null);

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from <see cref="DatabaseOptions"/>.
    /// </summary>
    /// <remarks>
    /// The connection string comes from <see cref="DatabaseOptionsExtensions.ToSqlServerConnectionString"/>;
    /// <see cref="DatabaseOptions.CompatibilityLevel"/>, when set, is passed to <c>UseCompatibilityLevel</c>.
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureSqlServer">
    /// Optional SQL Server provider configuration. It runs after the options taken from <see cref="DatabaseOptions"/>,
    /// so it wins over them.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextSqlServer<TContext>(
        this IServiceCollection services,
        Action<SqlServerDbContextOptionsBuilder>? configureSqlServer) where TContext : DbContext
        => services.AddDbContextSqlServer<TContext>(configureSqlServer, configureContext: null);

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from <see cref="DatabaseOptions"/>,
    /// with access to the context's <see cref="DbContextOptionsBuilder"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The connection settings are the shared <c>Database</c> section with the context's own
    /// <c>Database:Contexts:{ContextTypeName}</c> section over it, key by key, so one context can use another database
    /// or server (<c>"Database": { "Contexts": { "MarketDbContext": { "Name": "Market" } } }</c>). Contexts on
    /// different databases migrate in parallel; contexts on one database migrate one after another.
    /// </para>
    /// <para>
    /// When the shared section has <see cref="DatabaseOptions.Raw"/>, a context section that sets a connection key
    /// (<c>Server</c>, <c>Name</c>, ...) without its own <c>Raw</c> is an error, because the shared <c>Raw</c> would win
    /// over it.
    /// </para>
    /// <para>
    /// The connection string comes from <see cref="DatabaseOptionsExtensions.ToSqlServerConnectionString"/>;
    /// <see cref="DatabaseOptions.CompatibilityLevel"/>, when set, is passed to <c>UseCompatibilityLevel</c>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureSqlServer">
    /// Optional SQL Server provider configuration. It runs after the options taken from <see cref="DatabaseOptions"/>,
    /// so it wins over them.
    /// </param>
    /// <param name="configureContext">
    /// Optional configuration of the context's options (interceptors, logging, another <c>UseSqlServer</c>
    /// connection). It runs last.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextSqlServer<TContext>(
        this IServiceCollection services,
        Action<SqlServerDbContextOptionsBuilder>? configureSqlServer,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureContext) where TContext : DbContext
    {
        services.AddMigrationGateServices<TContext>();

        services.AddDbContextFactory<TContext>((serviceProvider, options) =>
        {
            var databaseOptions = ContextDatabaseOptions.For(serviceProvider, typeof(TContext));

            options.UseSqlServer(databaseOptions.ToSqlServerConnectionString(), sql =>
            {
                if (databaseOptions.CompatibilityLevel is { } compatibilityLevel)
                    sql.UseCompatibilityLevel(compatibilityLevel);

                configureSqlServer?.Invoke(sql);
            });
            options.AddMigrationGate<TContext>(serviceProvider);

            configureContext?.Invoke(serviceProvider, options);
        });

        return services;
    }

    /// <summary>
    /// Sets the startup-migration defaults of every context (<see cref="DatabaseMigrationOptions"/>). Values in
    /// configuration under <c>Database:Migrations</c> override these. A value set for a context
    /// (<see cref="MigrationOptions"/>) wins over both. Call it before or after the contexts are registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Sets the defaults.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection ConfigureDatabaseMigrations(
        this IServiceCollection services,
        Action<DatabaseMigrationOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        services.AddMigrationSettings();
        services.Configure(configure);

        return services;
    }

    /// <summary>
    /// Applies pending migrations of <typeparamref name="TContext"/> on startup, in the mode resolved from the global
    /// <see cref="DatabaseMigrationOptions"/> (default: <see cref="MigrationMode.Gated"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Before 1.1.4 this always meant background migration.
    /// </para>
    /// <para>
    /// <see cref="MigrationMode.Gated"/> needs the gate in the context options: <c>AddDbContextSqlServer</c> adds it;
    /// for options built elsewhere call <see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>. Without it
    /// the migration blocks startup instead.
    /// </para>
    /// <para>
    /// If the host uses health checks (<c>AddHealthChecks()</c>), a check named <c>database-migrations</c> (tags
    /// <c>database</c>, <c>migrations</c>, <c>ready</c>) is Unhealthy while a gated migration is in progress or has
    /// failed, and Healthy otherwise. Nothing is added to hosts without health checks.
    /// </para>
    /// <para>
    /// The context must be registered with an <see cref="IDbContextFactory{TContext}"/>. EF Core migrations are not
    /// supported with NativeAOT. Use migration bundles for AOT scenarios.
    /// </para>
    /// </remarks>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbMigrationSqlServerCore<TContext>(mode: null, autoMigrate: null);

    /// <summary>
    /// Applies pending migrations of <typeparamref name="TContext"/> on startup in <paramref name="mode"/>, whatever
    /// the global <see cref="DatabaseMigrationOptions.Mode"/>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="mode">How the migrations of this context are applied.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// See <see cref="AddDbMigrationSqlServer{TContext}(IServiceCollection)"/>.
    /// </remarks>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<TContext>(
        this IServiceCollection services,
        MigrationMode mode) where TContext : DbContext
        => services.AddDbMigrationSqlServerCore<TContext>(mode, autoMigrate: null);

    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    private static IServiceCollection AddDbMigrationSqlServerCore<TContext>(
        this IServiceCollection services,
        MigrationMode? mode,
        bool? autoMigrate) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddMigrationSettings();
        services.AddMigrationGateServices<TContext>();

        // Explicit per-context values; read back at runtime, after every registration (the last explicit one wins).
        if (mode is not null || autoMigrate is not null)
        {
            services.Configure<MigrationOptions>(MigrationGate<TContext>.OptionsName, options =>
            {
                if (mode is { } explicitMode)
                    options.Mode = explicitMode;

                if (autoMigrate is { } explicitAutoMigrate)
                    options.AutoMigrate = explicitAutoMigrate;
            });
        }

        if (services.Any(descriptor => descriptor.ServiceType == typeof(MigrationRegistration<TContext>)))
            return services;

        services.AddSingleton(new MigrationRegistration<TContext>(
            DatabaseMigrator<TContext>.GetPendingMigrationsAsync,
            DatabaseMigrator<TContext>.MigrateAsync));
        services.TryAddSingleton<MigrationRunner<TContext>>();

        // Health check "database-migrations": inert unless the host calls AddHealthChecks().
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<HealthCheckServiceOptions>, MigrationHealthCheckSetup>());

        // The hosted service is chosen when the host resolves it, once every setting is known.
        services.AddSingleton<IHostedService>(serviceProvider => CreateMigrationService<TContext>(serviceProvider));

        return services;
    }

    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    private static IHostedService CreateMigrationService<TContext>(IServiceProvider serviceProvider) where TContext : DbContext
    {
        var gate = serviceProvider.GetRequiredService<MigrationGate<TContext>>();

        return gate.Resolve() switch
        {
            MigrationPlan.Background => ActivatorUtilities.CreateInstance<MigrationEvent<TContext>>(serviceProvider),
            MigrationPlan.Blocking => ActivatorUtilities.CreateInstance<BlockingMigrationEvent<TContext>>(serviceProvider),
            _ => new GatedMigrationEvent<TContext>(gate, serviceProvider),
        };
    }

    private static void AddMigrationSettings(this IServiceCollection services)
    {
        services.AddOptions();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<DatabaseMigrationOptions>, DatabaseMigrationConfiguration>(
            serviceProvider => new DatabaseMigrationConfiguration(serviceProvider.GetService<IConfiguration>())));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DatabaseMigrationOptions>, DatabaseMigrationOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MigrationOptions>, MigrationOptionsValidator>());
    }

    private static void AddMigrationGateServices<TContext>(this IServiceCollection services) where TContext : DbContext
    {
        services.TryAddSingleton(serviceProvider => new MigrationTelemetry(serviceProvider.GetService<IMeterFactory>()));
        services.TryAddSingleton(serviceProvider => new MigrationGate<TContext>(serviceProvider));
        services.TryAddSingleton(serviceProvider => new MigrationGateInterceptor<TContext>(serviceProvider.GetRequiredService<MigrationGate<TContext>>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMigrationGate, MigrationGate<TContext>>(
            serviceProvider => serviceProvider.GetRequiredService<MigrationGate<TContext>>()));
    }

    /// <summary>
    /// Registers an IDatabaseExtension for AOT-safe resolution.
    /// Use this to register extensions that will be resolved via keyed services.
    /// </summary>
    /// <typeparam name="TExtension">The extension data type.</typeparam>
    /// <typeparam name="TImplementation">The extension implementation type.</typeparam>
    [RequiresDynamicCode("DI registration requires dynamic code for generic types.")]
    public static IServiceCollection AddDatabaseExtension<TExtension, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services)
        where TExtension : class
        where TImplementation : class, IDatabaseExtension<TExtension>
    {
        var extensionKey = $"Extension:{typeof(TExtension).FullName}";

        // Register as keyed service for AOT-safe resolution
        services.AddKeyedScoped<IDatabaseExtension, TImplementation>(extensionKey);

        // Also register as generic interface for backwards compatibility
        services.TryAddScoped<IDatabaseExtension<TExtension>, TImplementation>();

        // Register non-generic for enumeration
        services.AddScoped<IDatabaseExtension>(sp => sp.GetRequiredService<IDatabaseExtension<TExtension>>());

        return services;
    }
}
