using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases;
using Zonit.Extensions.Databases.EntityFrameworkCore;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions;

/// <summary>
/// Registration of SQL Server contexts.
/// </summary>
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
    /// from <see cref="SqlServerDatabaseOptions"/> (such as <see cref="SqlServerDatabaseOptions.CompatibilityLevel"/>),
    /// so it wins over them.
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
    /// Adds SQL Server database support: the <see cref="IDbContextFactory{TContext}"/>
    /// (<see cref="AddDbContextSqlServer{TContext}(IServiceCollection, Action{SqlServerDbContextOptionsBuilder}?, Action{IServiceProvider, DbContextOptionsBuilder}?)"/>),
    /// <see cref="RepositoryContext{TContext}"/> and the startup migration of the context.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <param name="configureSqlServer">
    /// SQL Server provider configuration, for example <c>sql =&gt; sql.EnableRetryOnFailure()</c> or
    /// <c>sql.MigrationsHistoryTable("__EFMigrationsHistory", "market")</c>. It runs after the options taken from
    /// <see cref="SqlServerDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <param name="configureContext">
    /// Configuration of the context's options, for example <c>(services, options) =&gt; options.AddInterceptors(...)</c>.
    /// It runs last, after the SQL Server options and the startup-migration wiring.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// The connection comes from the shared <c>Database</c> section, with the context's own
    /// <c>Database:Contexts:{ContextTypeName}</c> section over it.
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
        services.AddStartupMigration<TContext>(migrationOptions);
        services.AddScoped<RepositoryContext<TContext>>();

        return services;
    }

    /// <summary>
    /// Binds <see cref="SqlServerDatabaseOptions"/> (and <see cref="DatabaseOptions"/>) to the <c>Database</c> section
    /// of the application's configuration. <c>AddDbSqlServer</c> calls it; call it yourself only when you register the
    /// contexts another way.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// <para>
    /// The section is read from the <see cref="Microsoft.Extensions.Configuration.IConfiguration"/> service when the
    /// options are first used, so no service provider is built during registration and the configuration may be
    /// registered before or after this call.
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
        => services.AddDatabaseOptions<SqlServerDatabaseOptions>();

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from
    /// <see cref="SqlServerDatabaseOptions"/>. Its options include the <see cref="MigrationMode.Gated"/> wait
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
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from
    /// <see cref="SqlServerDatabaseOptions"/>.
    /// </summary>
    /// <remarks>
    /// The connection string comes from <see cref="DatabaseOptionsExtensions.ToSqlServerConnectionString"/>;
    /// <see cref="SqlServerDatabaseOptions.CompatibilityLevel"/>, when set, is passed to <c>UseCompatibilityLevel</c>.
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureSqlServer">
    /// Optional SQL Server provider configuration. It runs after the options taken from
    /// <see cref="SqlServerDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextSqlServer<TContext>(
        this IServiceCollection services,
        Action<SqlServerDbContextOptionsBuilder>? configureSqlServer) where TContext : DbContext
        => services.AddDbContextSqlServer<TContext>(configureSqlServer, configureContext: null);

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for SQL Server, configured from
    /// <see cref="SqlServerDatabaseOptions"/>, with access to the context's <see cref="DbContextOptionsBuilder"/>.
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
    /// <see cref="SqlServerDatabaseOptions.CompatibilityLevel"/>, when set, is passed to <c>UseCompatibilityLevel</c>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureSqlServer">
    /// Optional SQL Server provider configuration. It runs after the options taken from
    /// <see cref="SqlServerDatabaseOptions"/>, so it wins over them.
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
        => services.AddDbContextFactoryCore<TContext, SqlServerDatabaseOptions>(
            (databaseOptions, options) => options.UseSqlServer(databaseOptions.ToSqlServerConnectionString(), sql =>
            {
                if (databaseOptions.CompatibilityLevel is { } compatibilityLevel)
                    sql.UseCompatibilityLevel(compatibilityLevel);

                configureSqlServer?.Invoke(sql);
            }),
            configureContext);

    /// <summary>
    /// Same as <see cref="DatabaseServiceCollectionExtensions.AddDbMigration{TContext}(IServiceCollection)"/>, which
    /// applies to every provider: applies pending migrations of <typeparamref name="TContext"/> on startup.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbMigration<TContext>();

    /// <summary>
    /// Same as <see cref="DatabaseServiceCollectionExtensions.AddDbMigration{TContext}(IServiceCollection, MigrationMode)"/>:
    /// applies pending migrations of <typeparamref name="TContext"/> on startup in <paramref name="mode"/>.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="mode">How the migrations of this context are applied.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresDynamicCode("EF Core migrations require dynamic code generation.")]
    public static IServiceCollection AddDbMigrationSqlServer<[DynamicallyAccessedMembers(DbContextMembers.Required)] TContext>(
        this IServiceCollection services,
        MigrationMode mode) where TContext : DbContext
        => services.AddDbMigration<TContext>(mode);
}
