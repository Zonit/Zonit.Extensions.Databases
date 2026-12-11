using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using Xunit.Sdk;
using Zonit.Extensions.Databases.PostgreSql;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.PostgreSql;
using Zonit.Extensions.Databases.Tests.SqlServer;

namespace Zonit.Extensions.Databases.Tests.Integration;

/// <summary>
/// An empty database on a real server, dropped when disposed.
/// </summary>
public interface IIntegrationDatabase : IDisposable
{
    string ConnectionString { get; }

    /// <summary>
    /// The column type in SQL Server's spelling (<c>varchar(45) NOT NULL</c>, <c>char(2) NULL</c>,
    /// <c>decimal(18,4) NOT NULL</c>), so both providers are checked against one expectation.
    /// </summary>
    string ColumnType(string table, string column);

    /// <summary>
    /// Whether a table created with an unquoted name exists (case-insensitive).
    /// </summary>
    bool TableExists(string table);

    /// <summary>
    /// SQL that returns the row count of an unquoted table as one int column named <c>Value</c>.
    /// </summary>
    string CountSql(string table);
}

/// <summary>
/// A database provider the integration suite runs on: <see cref="SqlServer"/> when
/// <see cref="SqlServerTestDatabase.ServerVariable"/> is set, <see cref="PostgreSql"/> when
/// <see cref="PostgreSqlTestDatabase.ServerVariable"/> is set.
/// </summary>
public abstract class IntegrationProvider
{
    public static IntegrationProvider SqlServer { get; } = new SqlServerProvider();

    public static IntegrationProvider PostgreSql { get; } = new PostgreSqlProvider();

    public static IntegrationProvider Get(string name)
        => name switch
        {
            nameof(SqlServer) => SqlServer,
            nameof(PostgreSql) => PostgreSql,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    public abstract string Variable { get; }

    public bool IsConfigured => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 };

    public abstract IIntegrationDatabase CreateDatabase();

    public abstract IServiceCollection AddDb<TContext>(IServiceCollection services, Action<ContextMigrationOptions> configureMigration)
        where TContext : DbContext;

    public abstract IDatabaseRepository<TEntity> Repository<TEntity, TContext>(IDbContextFactory<TContext> factory, IServiceProvider services)
        where TEntity : class
        where TContext : DbContext;

    private sealed class SqlServerProvider : IntegrationProvider
    {
        public override string Variable => SqlServerTestDatabase.ServerVariable;

        public override IIntegrationDatabase CreateDatabase() => new SqlServerTestDatabase();

        public override IServiceCollection AddDb<TContext>(IServiceCollection services, Action<ContextMigrationOptions> configureMigration)
            => services.AddDbSqlServer<TContext>(configureMigration);

        public override IDatabaseRepository<TEntity> Repository<TEntity, TContext>(IDbContextFactory<TContext> factory, IServiceProvider services)
            => new Repo<TEntity, TContext>(factory, services);

        private sealed class Repo<TEntity, TContext>(IDbContextFactory<TContext> factory, IServiceProvider services)
            : SqlServerRepository<TEntity, TContext>(factory, services)
            where TEntity : class
            where TContext : DbContext;
    }

    private sealed class PostgreSqlProvider : IntegrationProvider
    {
        public override string Variable => PostgreSqlTestDatabase.ServerVariable;

        public override IIntegrationDatabase CreateDatabase() => new PostgreSqlTestDatabase();

        public override IServiceCollection AddDb<TContext>(IServiceCollection services, Action<ContextMigrationOptions> configureMigration)
            => services.AddDbPostgreSql<TContext>(configureMigration);

        public override IDatabaseRepository<TEntity> Repository<TEntity, TContext>(IDbContextFactory<TContext> factory, IServiceProvider services)
            => new Repo<TEntity, TContext>(factory, services);

        private sealed class Repo<TEntity, TContext>(IDbContextFactory<TContext> factory, IServiceProvider services)
            : PostgreSqlRepository<TEntity, TContext>(factory, services)
            where TEntity : class
            where TContext : DbContext;
    }
}

/// <summary>
/// One row of a theory, the provider's name, skipped when its server is not configured. Put one attribute per
/// provider on the theory, so a provider without a server shows up as skipped instead of missing.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public abstract class IntegrationDataAttribute : DataAttribute
{
    private readonly string _provider;

    protected IntegrationDataAttribute(string provider)
    {
        _provider = provider;
        var variable = IntegrationProvider.Get(provider).Variable;
        if (!IntegrationProvider.Get(provider).IsConfigured)
            Skip = $"Set {variable} to a {provider} connection string (without a database) to run it.";
    }

    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [[_provider]];
}

public sealed class SqlServerDataAttribute() : IntegrationDataAttribute(nameof(IntegrationProvider.SqlServer));

public sealed class PostgreSqlDataAttribute() : IntegrationDataAttribute(nameof(IntegrationProvider.PostgreSql));
