using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using Zonit.Extensions.Databases;
using Zonit.Extensions.Databases.PostgreSql;

namespace Zonit.Extensions;

/// <summary>
/// Registration of PostgreSQL contexts.
/// </summary>
public static class PostgreSqlServiceCollectionExtensions
{
    /// <summary>
    /// Adds PostgreSQL database support with default options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbPostgreSql<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbPostgreSql<TContext>(options => { });

    /// <summary>
    /// Adds PostgreSQL database support with configurable migration options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbPostgreSql<TContext>(
        this IServiceCollection services,
        Action<ContextMigrationOptions> configureMigration) where TContext : DbContext
        => services.AddDbPostgreSql<TContext>(configureMigration, configurePostgreSql: null);

    /// <summary>
    /// Adds PostgreSQL database support with configurable migration options and Npgsql provider options.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <param name="configurePostgreSql">
    /// Npgsql provider configuration, for example <c>npgsql =&gt; npgsql.EnableRetryOnFailure()</c>,
    /// <c>npgsql.SetPostgresVersion(15, 0)</c> or <c>npgsql.MigrationsAssembly("...")</c>. It runs after the options
    /// taken from <see cref="PostgreSqlDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbPostgreSql<TContext>(
        this IServiceCollection services,
        Action<ContextMigrationOptions> configureMigration,
        Action<NpgsqlDbContextOptionsBuilder>? configurePostgreSql) where TContext : DbContext
        => services.AddDbPostgreSql<TContext>(configureMigration, configurePostgreSql, configureContext: null);

    /// <summary>
    /// Adds PostgreSQL database support: the <see cref="IDbContextFactory{TContext}"/>
    /// (<see cref="AddDbContextPostgreSql{TContext}(IServiceCollection, Action{NpgsqlDbContextOptionsBuilder}?, Action{IServiceProvider, DbContextOptionsBuilder}?)"/>),
    /// <see cref="RepositoryContext{TContext}"/> and the startup migration of the context.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configureMigration">
    /// Startup-migration settings of this context. Unset values follow <see cref="DatabaseMigrationOptions"/>.
    /// </param>
    /// <param name="configurePostgreSql">
    /// Npgsql provider configuration, for example <c>npgsql =&gt; npgsql.EnableRetryOnFailure()</c> or
    /// <c>npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "market")</c>. It runs after the options taken from
    /// <see cref="PostgreSqlDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <param name="configureContext">
    /// Configuration of the context's options, for example <c>(services, options) =&gt; options.AddInterceptors(...)</c>.
    /// It runs last, after the Npgsql options and the startup-migration wiring.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// The connection comes from the shared <c>Database</c> section, with the context's own
    /// <c>Database:Contexts:{ContextTypeName}</c> section over it.
    /// </remarks>
    [RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static IServiceCollection AddDbPostgreSql<TContext>(
        this IServiceCollection services,
        Action<ContextMigrationOptions> configureMigration,
        Action<NpgsqlDbContextOptionsBuilder>? configurePostgreSql,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureContext) where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(configureMigration);

        var migrationOptions = new ContextMigrationOptions();
        configureMigration(migrationOptions);

        services.AddDbContextPostgreSql<TContext>(configurePostgreSql, configureContext);
        services.AddStartupMigration<TContext>(migrationOptions);
        services.AddScoped<RepositoryContext<TContext>>();

        return services;
    }

    /// <summary>
    /// Binds <see cref="PostgreSqlDatabaseOptions"/> (and <see cref="DatabaseOptions"/>) to the <c>Database</c>
    /// section of the application's configuration. <c>AddDbPostgreSql</c> calls it; call it yourself only when you
    /// register the contexts another way.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    /// <remarks>
    /// The section is read from the <see cref="Microsoft.Extensions.Configuration.IConfiguration"/> service when the
    /// options are first used. When the section, or the configuration service, is missing,
    /// <see cref="DatabaseException"/> ("Database configuration section not found.") is thrown when the host starts, or
    /// at the first database use if that comes first.
    /// </remarks>
    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    internal static IServiceCollection AddDbOptionsPostgreSql(this IServiceCollection services)
        => services.AddDatabaseOptions<PostgreSqlDatabaseOptions>();

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for PostgreSQL, configured from
    /// <see cref="PostgreSqlDatabaseOptions"/> (the <c>Database</c> section, bound here too): what
    /// <c>AddDbPostgreSql</c> registers without <c>RepositoryContext</c> and the startup migration. Its options include
    /// the <see cref="MigrationMode.Gated"/> wait
    /// (<see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>), which never waits unless the context has a
    /// gated startup migration.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextPostgreSql<TContext>(this IServiceCollection services) where TContext : DbContext
        => services.AddDbContextPostgreSql<TContext>(configurePostgreSql: null);

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for PostgreSQL, configured from
    /// <see cref="PostgreSqlDatabaseOptions"/>.
    /// </summary>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configurePostgreSql">
    /// Optional Npgsql provider configuration. It runs after the options taken from
    /// <see cref="PostgreSqlDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextPostgreSql<TContext>(
        this IServiceCollection services,
        Action<NpgsqlDbContextOptionsBuilder>? configurePostgreSql) where TContext : DbContext
        => services.AddDbContextPostgreSql<TContext>(configurePostgreSql, configureContext: null);

    /// <summary>
    /// Registers an <see cref="IDbContextFactory{TContext}"/> for PostgreSQL, configured from
    /// <see cref="PostgreSqlDatabaseOptions"/>, with access to the context's <see cref="DbContextOptionsBuilder"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The connection settings are the shared <c>Database</c> section with the context's own
    /// <c>Database:Contexts:{ContextTypeName}</c> section over it, key by key, so one context can use another database
    /// or server. Contexts on different databases migrate in parallel; contexts on one database migrate one after
    /// another.
    /// </para>
    /// <para>
    /// The connection string is <see cref="DatabaseOptions.Raw"/> when set, else built from the other options (a value
    /// with <c>;</c> or quotes is quoted; <see cref="DatabaseOptions.Parameters"/> win);
    /// <see cref="PostgreSqlDatabaseOptions.FullTextConfiguration"/> becomes the context's text search configuration
    /// (<see cref="PostgreSqlQueryExtensions.UseZonitFullTextConfiguration"/>).
    /// </para>
    /// </remarks>
    /// <typeparam name="TContext">The DbContext type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="configurePostgreSql">
    /// Optional Npgsql provider configuration. It runs after the options taken from
    /// <see cref="PostgreSqlDatabaseOptions"/>, so it wins over them.
    /// </param>
    /// <param name="configureContext">
    /// Optional configuration of the context's options (interceptors, logging, another <c>UseNpgsql</c> connection).
    /// It runs last.
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [RequiresUnreferencedCode("EF Core DbContext registration uses reflection.")]
    [RequiresDynamicCode("EF Core DbContext requires dynamic code generation.")]
    public static IServiceCollection AddDbContextPostgreSql<TContext>(
        this IServiceCollection services,
        Action<NpgsqlDbContextOptionsBuilder>? configurePostgreSql,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureContext) where TContext : DbContext
        => services
            .AddDbOptionsPostgreSql()
            .AddDbContextFactoryCore<TContext, PostgreSqlDatabaseOptions>(
                (databaseOptions, options) => options
                    .UseNpgsql(databaseOptions.ToPostgreSqlConnectionString(), configurePostgreSql)
                    .UseZonitFullTextConfiguration(databaseOptions.FullTextConfiguration),
                configureContext);
}
