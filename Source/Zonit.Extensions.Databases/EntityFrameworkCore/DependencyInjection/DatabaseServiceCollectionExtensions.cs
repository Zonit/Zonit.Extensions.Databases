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
using Zonit.Extensions.Databases;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.Migrations;
using Zonit.Extensions.Databases.SqlServer.Backgrounds;

namespace Zonit.Extensions;

/// <summary>
/// Startup-migration settings of one context, passed to <c>AddDbSqlServer&lt;TContext&gt;(options =&gt; ...)</c> or
/// <c>AddDbPostgreSql&lt;TContext&gt;(options =&gt; ...)</c>.
/// </summary>
/// <remarks>
/// For each setting, a value set here wins over the global <see cref="DatabaseMigrationOptions"/> (set with
/// <see cref="DatabaseServiceCollectionExtensions.ConfigureDatabaseMigrations"/> or in configuration under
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

/// <summary>
/// Registration every provider shares: startup-migration settings and migrations of a context registered another way,
/// and <see cref="IDatabaseExtension{TExtension}"/> providers. The provider packages add <c>AddDbSqlServer</c> and
/// <c>AddDbPostgreSql</c>, which use these.
/// </summary>
public static class DatabaseServiceCollectionExtensions
{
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
    /// <see cref="DatabaseMigrationOptions"/> (default: <see cref="MigrationMode.Gated"/>). <c>AddDbSqlServer</c> and
    /// <c>AddDbPostgreSql</c> call it; call it yourself for a context registered another way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="MigrationMode.Gated"/> needs the gate in the context options: <c>AddDbContextSqlServer</c> and
    /// <c>AddDbContextPostgreSql</c> add it; for options built elsewhere call
    /// <see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>. Without it the migration blocks startup instead.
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
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigration<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbMigrationCore<TContext>(mode: null, autoMigrate: null);

    /// <summary>
    /// Applies pending migrations of <typeparamref name="TContext"/> on startup in <paramref name="mode"/>, whatever
    /// the global <see cref="DatabaseMigrationOptions.Mode"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="AddDbMigration{TContext}(IServiceCollection)"/>.
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="mode">How the migrations of this context are applied.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigration<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(
        this IServiceCollection services,
        MigrationMode mode) where TContext : DbContext
        => services.AddDbMigrationCore<TContext>(mode, autoMigrate: null);

    /// <summary>
    /// Registers an <see cref="IDatabaseExtension{TExtension}"/> provider for <c>.Extension(x =&gt; x.Property)</c>: the
    /// provider of the property type <typeparamref name="TExtension"/>.
    /// </summary>
    /// <typeparam name="TExtension">The extension data type, the type of the entity property.</typeparam>
    /// <typeparam name="TImplementation">The provider.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// Registered scoped as <see cref="IDatabaseExtension{TExtension}"/>, and as a keyed <see cref="IDatabaseExtension"/>
    /// that resolves the same instance, for the query builder. Called again for the same <typeparamref name="TExtension"/>,
    /// the last registration wins for both.
    /// </remarks>
    [RequiresDynamicCode("DI registration requires dynamic code for generic types.")]
    public static IServiceCollection AddDatabaseExtension<TExtension, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>(this IServiceCollection services)
        where TExtension : class
        where TImplementation : class, IDatabaseExtension<TExtension>
    {
        // The last registration wins: resolving a service returns its last descriptor.
        services.AddScoped<IDatabaseExtension<TExtension>, TImplementation>();

        // Keyed, for the query builder: resolves without reflection, and forwards, so it is the same provider.
        services.AddKeyedScoped<IDatabaseExtension>(
            DatabaseExtensionKey.Of(typeof(TExtension)),
            static (serviceProvider, _) => serviceProvider.GetRequiredService<IDatabaseExtension<TExtension>>());

        return services;
    }

    /// <summary>
    /// Binds the provider's options class (and <see cref="DatabaseOptions"/>, for applications that read the shared
    /// settings) to the <c>Database</c> section, once however often it is called.
    /// </summary>
    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    internal static IServiceCollection AddDatabaseOptions<TOptions>(this IServiceCollection services)
        where TOptions : DatabaseOptions
    {
        services.AddDatabaseSection<DatabaseOptions>();

        if (typeof(TOptions) != typeof(DatabaseOptions))
            services.AddDatabaseSection<TOptions>();

        return services;
    }

    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    private static void AddDatabaseSection<TOptions>(this IServiceCollection services) where TOptions : DatabaseOptions
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<TOptions>, DatabaseSectionBinder<TOptions>>(
            serviceProvider => new DatabaseSectionBinder<TOptions>(serviceProvider)));

        // Resolves the options when the host starts, so a missing section stops startup.
        services.AddOptions<TOptions>().ValidateOnStart();
    }

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> whose options come from the context's
    /// <typeparamref name="TOptions"/> (<see cref="ContextDatabaseOptions"/>), with the migration gate.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="useProvider">Selects the provider, for example <c>options.UseSqlServer(...)</c>.</param>
    /// <param name="configureContext">The application's configuration of the options; runs last.</param>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    internal static IServiceCollection AddDbContextFactoryCore<TContext, TOptions>(
        this IServiceCollection services,
        Action<TOptions, DbContextOptionsBuilder> useProvider,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureContext)
        where TContext : DbContext
        where TOptions : DatabaseOptions
    {
        services.AddMigrationGateServices<TContext>();

        services.AddDbContextFactory<TContext>((serviceProvider, options) =>
        {
            useProvider(ContextDatabaseOptions.For<TOptions>(serviceProvider, typeof(TContext)), options);
            options.AddMigrationGate<TContext>(serviceProvider);

            configureContext?.Invoke(serviceProvider, options);
        });

        return services;
    }

    /// <summary>
    /// Registers the startup migration of <typeparamref name="TContext"/> with the context's settings; nothing when
    /// <paramref name="migrationOptions"/> sets <c>AutoMigrate = false</c>.
    /// </summary>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    internal static IServiceCollection AddStartupMigration<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(
        this IServiceCollection services,
        MigrationOptions migrationOptions) where TContext : DbContext
    {
        // An explicit AutoMigrate = false wins over any global value, so it is final here and nothing is registered.
        if (migrationOptions.ExplicitAutoMigrate is not false)
        {
            services.AddDbMigrationCore<TContext>(migrationOptions.Mode, migrationOptions.ExplicitAutoMigrate);
        }

        return services;
    }

    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    private static IServiceCollection AddDbMigrationCore<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(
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
            static (serviceProvider, cancellationToken)
                => serviceProvider.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync(cancellationToken),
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
}
