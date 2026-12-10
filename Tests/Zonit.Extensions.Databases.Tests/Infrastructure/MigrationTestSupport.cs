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
/// A second context with one migration, <see cref="CreateOthersMigration"/>, for tests with two contexts.
/// </summary>
public class OtherMigratingDbContext(DbContextOptions<OtherMigratingDbContext> options) : DbContext(options);

[DbContext(typeof(OtherMigratingDbContext))]
[Migration(Id)]
public class CreateOthersMigration : Migration
{
    public const string Id = "20260101000000_CreateOthers";
    public const string Sql = "CREATE TABLE Others (Id INTEGER PRIMARY KEY)";

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);
}

/// <summary>
/// A third context with one migration, <see cref="CreateThirdsMigration"/>, for tests with several contexts.
/// </summary>
public class ThirdMigratingDbContext(DbContextOptions<ThirdMigratingDbContext> options) : DbContext(options);

[DbContext(typeof(ThirdMigratingDbContext))]
[Migration(Id)]
public class CreateThirdsMigration : Migration
{
    public const string Id = "20260101000000_CreateThirds";
    public const string Sql = "CREATE TABLE Thirds (Id INTEGER PRIMARY KEY)";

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

    public bool Exists => File.Exists(_path);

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
/// Records which context ran each command, in order, and slows every command down so that migrations running at the
/// same time would interleave. Commands containing <see cref="ProbeMarker"/> (the test's own queries) are not recorded.
/// </summary>
/// <remarks>
/// The pending-migration check (phase 1) only reads (<c>SELECT</c>); applying migrations (phase 2) writes: EF Core's
/// migration lock, the history table, the migration itself. So a context's apply span runs from its first command that
/// is not a <c>SELECT</c> to its last one.
/// </remarks>
public sealed class MigrationCommandRecorder : DbCommandInterceptor
{
    public const string ProbeMarker = "'probe'";

    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(20);
    private readonly ConcurrentQueue<(Type Context, bool Writes)> _commands = new();

    public IReadOnlyList<(Type Context, bool Writes)> Commands => _commands.ToList();

    /// <summary>
    /// How many contexts applied migrations at the same time, at most.
    /// </summary>
    public int MaxConcurrentMigrations()
    {
        var spans = ApplySpans();
        return Enumerable.Range(0, Commands.Count).Max(i => spans.Count(s => s.First <= i && i <= s.Last));
    }

    /// <summary>
    /// The contexts in the order they started applying migrations.
    /// </summary>
    public IReadOnlyList<Type> MigrationOrder() => ApplySpans().OrderBy(s => s.First).Select(s => s.Context).ToList();

    private List<(Type Context, int First, int Last)> ApplySpans()
        => Commands
            .Select((command, index) => (command.Context, command.Writes, index))
            .Where(c => c.Writes)
            .GroupBy(c => c.Context)
            .Select(g => (g.Key, g.Min(c => c.index), g.Max(c => c.index)))
            .ToList();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await RecordAsync(command, eventData, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await RecordAsync(command, eventData, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        await RecordAsync(command, eventData, cancellationToken);
        return result;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Record(command, eventData);
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Record(command, eventData);
        return result;
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Record(command, eventData);
        return result;
    }

    private async Task RecordAsync(DbCommand command, CommandEventData eventData, CancellationToken cancellationToken)
    {
        if (TryRecord(command, eventData))
            await Task.Delay(Delay, cancellationToken);
    }

    private void Record(DbCommand command, CommandEventData eventData)
    {
        if (TryRecord(command, eventData))
            Thread.Sleep(Delay);
    }

    private bool TryRecord(DbCommand command, CommandEventData eventData)
    {
        if (eventData.Context is null || command.CommandText.Contains(ProbeMarker, StringComparison.Ordinal))
            return false;

        _commands.Enqueue((eventData.Context.GetType(), !command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)));
        return true;
    }
}

/// <summary>
/// Runs <see cref="Callback"/> before a command whose text contains <paramref name="marker"/>.
/// </summary>
public sealed class CallbackCommandInterceptor(string marker) : DbCommandInterceptor
{
    public Func<Task>? Callback { get; set; }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Callback is not null && command.CommandText.Contains(marker, StringComparison.Ordinal))
            await Callback();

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

    public ConcurrentQueue<(string Category, EventId EventId, LogLevel Level)> Events { get; } = new();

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
        {
            collector.Messages.Enqueue((category, formatter(state, exception)));
            collector.Events.Enqueue((category, eventId, logLevel));
        }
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


/// <summary>
/// Hosts with startup migrations of one context on a <see cref="SqliteTestDatabase"/>.
/// </summary>
public static class MigrationHosts
{
    public static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Builds a host whose <typeparamref name="TContext"/> is registered with its own factory (Sqlite) plus
    /// <c>AddDbMigrationSqlServer</c>, the way a consumer with its own options would.
    /// </summary>
    /// <param name="mode">The per-context mode; <see langword="null"/> follows the global settings.</param>
    /// <param name="gate">Whether the options get <c>AddMigrationGate</c>.</param>
    public static IHost Build<TContext>(
        SqliteTestDatabase database,
        MigrationMode? mode = null,
        HoldingCommandInterceptor? hold = null,
        SchemaProbe? probe = null,
        LogCollector? logs = null,
        Action<IServiceCollection>? configure = null,
        bool gate = true)
        where TContext : DbContext
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

        if (logs is not null)
            builder.Logging.AddProvider(logs);

        // Registered before the migration service on purpose.
        if (probe is not null)
            builder.Services.AddSingleton<IHostedService>(probe);

        AddContext<TContext>(builder.Services, database, mode, hold, gate);

        configure?.Invoke(builder.Services);

        return builder.Build();
    }

    public static void AddContext<TContext>(
        IServiceCollection services,
        SqliteTestDatabase database,
        MigrationMode? mode = null,
        IInterceptor? hold = null,
        bool gate = true)
        where TContext : DbContext
    {
        services.AddDbContextFactory<TContext>((serviceProvider, options) =>
        {
            database.Configure(options, hold);
            if (gate)
                options.AddMigrationGate<TContext>(serviceProvider);
        });

        if (mode is { } explicitMode)
            services.AddDbMigrationSqlServer<TContext>(explicitMode);
        else
            services.AddDbMigrationSqlServer<TContext>();
    }

    /// <summary>
    /// Counts the rows of <c>Items</c> through the host's (gated) <see cref="MigratingDbContext"/>.
    /// </summary>
    public static async Task<int> CountItemsAsync(IHost host, CancellationToken cancellationToken = default)
    {
        await using var context = await host.Services
            .GetRequiredService<IDbContextFactory<MigratingDbContext>>()
            .CreateDbContextAsync(cancellationToken);

        return await context.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Items").SingleAsync(cancellationToken);
    }

    /// <summary>
    /// Same as <see cref="CountItemsAsync"/>, with the synchronous API.
    /// </summary>
    public static int CountItems(IHost host)
    {
        using var context = host.Services.GetRequiredService<IDbContextFactory<MigratingDbContext>>().CreateDbContext();
        return context.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Items").Single();
    }

    /// <summary>
    /// Runs a trivial statement through the host's <typeparamref name="TContext"/>.
    /// </summary>
    public static async Task UseAsync<TContext>(IHost host) where TContext : DbContext
    {
        await using var context = await host.Services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync();
        await context.Database.ExecuteSqlRawAsync("SELECT 1");
    }

    /// <summary>
    /// Runs a trivial statement through the host's <typeparamref name="TContext"/> that
    /// <see cref="MigrationCommandRecorder"/> does not record.
    /// </summary>
    public static async Task ProbeAsync<TContext>(IHost host) where TContext : DbContext
    {
        await using var context = await host.Services.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync();
        await context.Database.ExecuteSqlRawAsync("SELECT " + MigrationCommandRecorder.ProbeMarker);
    }

    /// <summary>
    /// The connection interceptor the gate added to the host's options for <typeparamref name="TContext"/>.
    /// </summary>
    public static DbConnectionInterceptor GateInterceptor<TContext>(IHost host) where TContext : DbContext
        => host.Services.GetRequiredService<DbContextOptions<TContext>>()
            .FindExtension<CoreOptionsExtension>()!
            .Interceptors!
            .OfType<DbConnectionInterceptor>()
            .Single();

    public static BackgroundService BackgroundMigrationService(IHost host)
        => host.Services.GetServices<IHostedService>().OfType<BackgroundService>().Single();
}

/// <summary>
/// A hosted service that uses the database in its <c>StartAsync</c>, the way an application's own initializer does:
/// it reads the pending migrations of <typeparamref name="TContext"/> and applies them if there are any.
/// </summary>
public sealed class MigratingInitializer<TContext>(IDbContextFactory<TContext> factory) : IHostedService
    where TContext : DbContext
{
    public int? PendingAtStart { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);

        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        PendingAtStart = pending.Count;

        if (pending.Count > 0)
            await context.Database.MigrateAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
