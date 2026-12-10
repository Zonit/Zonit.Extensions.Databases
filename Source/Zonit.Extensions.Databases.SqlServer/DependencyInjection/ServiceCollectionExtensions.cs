using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases.SqlServer.Backgrounds;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases;

#if !DEBUG
using Microsoft.Extensions.Logging;
#endif

namespace Zonit.Extensions;

/// <summary>
/// Configuration options for database migrations.
/// </summary>
public sealed class MigrationOptions
{
    /// <summary>
    /// Whether to apply pending EF Core migrations on application startup. Default: true.
    /// </summary>
    public bool AutoMigrate { get; set; } = true;

    /// <summary>
    /// Whether startup migrations run in the background (<see langword="true"/>, the default) or block startup
    /// (<see langword="false"/>). Only used when <see cref="AutoMigrate"/> is <see langword="true"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see langword="true"/>: migrations run in a <c>BackgroundService</c>. The host does not wait for them: other
    /// hosted services start, and an ASP.NET Core app may serve requests, while the schema is still being migrated.
    /// A failure is logged and, with the default <c>BackgroundServiceExceptionBehavior.StopHost</c>, stops the host.
    /// </para>
    /// <para>
    /// <see langword="false"/>: migrations complete before the host starts any hosted service, and so before an
    /// ASP.NET Core app serves requests. They run in <c>IHostedLifecycleService.StartingAsync</c>, which the host
    /// awaits before calling <c>StartAsync</c> on any hosted service, so the registration order does not matter.
    /// A failure aborts startup: <c>IHost.StartAsync</c> (and <c>app.Run()</c>) throws.
    /// </para>
    /// <para>
    /// In both modes migrations of one context type never run concurrently within the process.
    /// </para>
    /// </remarks>
    public bool UseBackgroundMigration { get; set; } = true;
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
    /// <param name="configureMigration">Optional migration configuration.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbSqlServer<TContext>(
        this IServiceCollection services,
        Action<MigrationOptions> configureMigration) where TContext : DbContext
    {
        var migrationOptions = new MigrationOptions();
        configureMigration(migrationOptions);

#if !DEBUG
        services.AddLogging(builder =>
        {
            builder.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        });
#endif

        services.AddDbOptionsSqlServer();
        services.AddDbContextSqlServer<TContext>();

        if (migrationOptions.AutoMigrate)
        {
            services.AddDbMigrationSqlServer<TContext>(migrationOptions.UseBackgroundMigration);
        }

        services.AddScoped<Context<TContext>>();
        services.AddScoped<RepositoryContext<TContext>>();

        return services;
    }

    /// <summary>
    /// Inicjalize Database, config etc.
    /// Only register Program.cs
    /// </summary>
    /// <param name="services"></param>
    /// <returns></returns>
    /// <remarks>
    /// Uses configuration binding which requires dynamic code generation for AOT.
    /// Consider using manual configuration for full AOT compatibility.
    /// </remarks>
    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    public static IServiceCollection AddDbOptionsSqlServer(this IServiceCollection services)
    {
        var serviceProvider = services.BuildServiceProvider();
        var configuration = serviceProvider.GetService<IConfiguration>();

        var databaseSection = configuration?.GetSection("Database");
        if (databaseSection is null || databaseSection.Exists() is false)
            throw new DatabaseException("Database configuration section not found.");

        services.AddOptions<DatabaseOptions>()
            .Configure<IConfiguration>(
                (options, configuration) =>
                    configuration.GetSection("Database").Bind(options));

        return services;
    }

    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextSqlServer<TContext>(this IServiceCollection services) where TContext : DbContext
    {
        services.AddDbContextFactory<TContext>((serviceProvider, options) =>
        {
            var databaseOptions = serviceProvider.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            options.UseSqlServer($"Server={databaseOptions.Server};Database={databaseOptions.Name};user={databaseOptions.User};Password={databaseOptions.Password};{databaseOptions.Parameters}");
        });

        return services;
    }

    /// <summary>
    /// Adds a hosted service that applies pending migrations of <typeparamref name="TContext"/> in the background
    /// (a BackgroundService; startup does not wait for it). Same as
    /// <c>AddDbMigrationSqlServer&lt;TContext&gt;(useBackgroundMigration: true)</c>.
    /// </summary>
    /// <remarks>
    /// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
    /// </remarks>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbMigrationSqlServer<TContext>(useBackgroundMigration: true);

    /// <summary>
    /// Adds a hosted service that applies pending migrations of <typeparamref name="TContext"/> on startup.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="useBackgroundMigration">
    /// <see langword="true"/>: run in the background; startup does not wait. <see langword="false"/>: block startup
    /// until the migrations are applied, before any hosted service starts; a failure aborts startup.
    /// See <see cref="MigrationOptions.UseBackgroundMigration"/>.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// EF Core migrations are not supported with NativeAOT. Use migration bundles for AOT scenarios.
    /// </remarks>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<TContext>(
        this IServiceCollection services,
        bool useBackgroundMigration) where TContext : DbContext
    {
        if (useBackgroundMigration)
            services.AddHostedService<MigrationEvent<TContext>>();
        else
            services.AddHostedService<BlockingMigrationEvent<TContext>>();

        return services;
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
