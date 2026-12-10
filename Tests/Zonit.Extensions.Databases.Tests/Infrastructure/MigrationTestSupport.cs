using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Zonit.Extensions.Databases.Tests.Infrastructure;

/// <summary>
/// Context with one migration, <see cref="CreateItemsMigration"/>.
/// </summary>
public class MigratingDbContext(DbContextOptions<MigratingDbContext> options) : DbContext(options);

[DbContext(typeof(MigratingDbContext))]
[Migration(Id)]
public class CreateItemsMigration : Migration
{
    public const string Id = "20260101000000_CreateItems";
    public const string Sql = "CREATE TABLE Items (Id INTEGER PRIMARY KEY)";

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);
}

/// <summary>
/// Context whose only migration fails.
/// </summary>
public class BrokenMigrationDbContext(DbContextOptions<BrokenMigrationDbContext> options) : DbContext(options);

[DbContext(typeof(BrokenMigrationDbContext))]
[Migration("20260101000000_Broken")]
public class BrokenMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("THIS IS NOT SQL");
}

/// <summary>
/// A throwaway SQLite database file (pooling off, so the file is released when connections close).
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"zonit-databases-tests-{Guid.NewGuid():N}.db");

    public string ConnectionString => $"Data Source={_path};Pooling=False";

    public void Configure(DbContextOptionsBuilder options, IInterceptor? interceptor = null)
    {
        options.UseSqlite(ConnectionString);
        // The test contexts have no model snapshot; EF would otherwise refuse to migrate.
        options.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        if (interceptor is not null)
            options.AddInterceptors(interceptor);
    }

    public async Task<List<string>> GetAppliedMigrationsAsync()
    {
        var options = new DbContextOptionsBuilder<MigratingDbContext>();
        Configure(options);
        await using var context = new MigratingDbContext(options.Options);
        return (await context.Database.GetAppliedMigrationsAsync()).ToList();
    }

    public void Dispose()
    {
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }
}

/// <summary>
/// Holds a command whose text contains <paramref name="marker"/> until <see cref="Release"/> is called.
/// Disposing releases it, so a failed assertion cannot leave a migration (and the migration gate) held.
/// </summary>
public sealed class HoldingCommandInterceptor(string marker) : DbCommandInterceptor, IDisposable
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completes when the command is being held.
    /// </summary>
    public Task Reached => _reached.Task;

    public void Release() => _release.TrySetResult();

    public void Dispose() => Release();

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains(marker, StringComparison.Ordinal))
        {
            _reached.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
        }

        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        if (command.CommandText.Contains(marker, StringComparison.Ordinal))
        {
            _reached.TrySetResult();
            _release.Task.GetAwaiter().GetResult();
        }

        return result;
    }
}

/// <summary>
/// Hosted service that records whether it was started and which migrations were applied at that moment.
/// </summary>
public sealed class SchemaProbe(SqliteTestDatabase database) : IHostedService
{
    public bool Started { get; private set; }

    public List<string>? AppliedAtStart { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Started = true;
        AppliedAtStart = await database.GetAppliedMigrationsAsync();
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Collects formatted log messages from every logger.
/// </summary>
public sealed class LogCollector : ILoggerProvider
{
    public ConcurrentQueue<(string Category, string Message)> Messages { get; } = new();

    /// <summary>
    /// "Applying N pending migrations" messages logged by the library or by <see cref="MigrationsBeforeStartWorkaround"/>
    /// (EF Core's own "Applying migration '...'" messages are excluded).
    /// </summary>
    public List<string> MigrationRuns => Messages
        .Where(m => m.Category.StartsWith("Zonit.Extensions.Databases", StringComparison.Ordinal)
                    && m.Message.StartsWith("Applying", StringComparison.Ordinal))
        .Select(m => m.Message)
        .ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(LogCollector collector, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => collector.Messages.Enqueue((category, formatter(state, exception)));
    }
}

/// <summary>
/// Replica of a consumer's blocking-migration workaround (Stand's <c>DatabaseMigrationsBeforeStart</c>): inserted
/// first, it finds the library's <c>MigrationEvent&lt;TContext&gt;</c> hosted services by type name and migrates their
/// contexts in its own <c>StartAsync</c>, before the other hosted services start.
/// </summary>
public sealed class MigrationsBeforeStartWorkaround(IServiceProvider services, ILogger<MigrationsBeforeStartWorkaround> logger)
    : IHostedService
{
    public const string MigrationEventTypeName = "Zonit.Extensions.Databases.SqlServer.Backgrounds.MigrationEvent`1";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var contextTypes = services.GetServices<IHostedService>()
            .Select(service => service.GetType())
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition().FullName == MigrationEventTypeName)
            .Select(type => type.GetGenericArguments()[0])
            .Distinct()
            .ToList();

        foreach (var contextType in contextTypes)
        {
            var factoryType = typeof(IDbContextFactory<>).MakeGenericType(contextType);
            var factory = services.GetRequiredService(factoryType);
            var createContext = factoryType.GetMethod(nameof(IDbContextFactory<DbContext>.CreateDbContext))!;

            await using var context = (DbContext)createContext.Invoke(factory, null)!;

            var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pending.Count == 0)
                continue;

            logger.LogInformation("Applying {Count} pending migrations for {Context} before startup", pending.Count, contextType.Name);
            await context.Database.MigrateAsync(cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
