using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Zonit.Extensions.Databases.Testing;

/// <summary>
/// A database for one test: the app's own <typeparamref name="TContext"/>, repositories and registrations, on SQLite in
/// memory or on a real server (<see cref="TestDatabaseOptions.UseServer"/>). Each instance has its own empty
/// database with the model's tables, and removes it when disposed.
/// </summary>
/// <example>
/// <code>
/// await using var database = await TestDatabase&lt;AppDbContext&gt;.CreateAsync(services =&gt;
/// {
///     services.AddDbSqlServer&lt;AppDbContext&gt;();          // the app's own registration
///     services.AddScoped&lt;IBlogRepository, BlogRepository&gt;();
/// });
///
/// var blogs = database.GetRequiredService&lt;IBlogRepository&gt;();
/// await blogs.AddAsync(new Blog { Title = "Hello" });
/// </code>
/// </example>
/// <typeparam name="TContext">The app's context.</typeparam>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT; creating and dropping the database builds the model at run time.")]
public sealed class TestDatabase<[DynamicallyAccessedMembers(ContextMembers)] TContext> : IAsyncDisposable
    where TContext : DbContext
{
    // What EF Core needs of a context type (its constructors and DbSet properties).
    private const DynamicallyAccessedMemberTypes ContextMembers =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicProperties;

    private readonly ServiceProvider _root;
    private readonly AsyncServiceScope _scope;
    private readonly SqliteConnection? _keepAlive;
    private bool _disposed;

    private TestDatabase(ServiceProvider root, string connectionString, SqliteConnection? keepAlive)
    {
        _root = root;
        _scope = root.CreateAsyncScope();
        _keepAlive = keepAlive;
        ConnectionString = connectionString;
    }

    /// <summary>
    /// The services of the test, from one scope that lives as long as the database, like one request of the app.
    /// </summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    /// <summary>
    /// The connection string of the database: the SQLite in-memory one, or the server one with the created database.
    /// </summary>
    public string ConnectionString { get; }

    /// <summary>
    /// <see langword="true"/> when the database is SQLite in memory, <see langword="false"/> on a server.
    /// </summary>
    public bool IsInMemory => _keepAlive is not null;

    /// <summary>
    /// Creates the database with the services <paramref name="configureServices"/> registers, on SQLite in memory.
    /// </summary>
    /// <param name="configureServices">
    /// Registers what the test uses, as the app does: the context (for example <c>AddDbSqlServer&lt;TContext&gt;()</c>)
    /// and the repositories. The context's provider and connection are replaced with the test database; when the
    /// context is not registered, it is registered with <c>AddDbContextFactory</c>.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The database, with the model's tables.</returns>
    public static Task<TestDatabase<TContext>> CreateAsync(
        Action<IServiceCollection> configureServices,
        CancellationToken cancellationToken = default)
        => CreateAsync(configureServices, configure: null, cancellationToken);

    /// <summary>
    /// Creates the database with the services <paramref name="configureServices"/> registers, where
    /// <paramref name="configure"/> says.
    /// </summary>
    /// <param name="configureServices">
    /// Registers what the test uses, as the app does: the context (for example <c>AddDbSqlServer&lt;TContext&gt;()</c>)
    /// and the repositories. The context's provider and connection are replaced with the test database; when the
    /// context is not registered, it is registered with <c>AddDbContextFactory</c>.
    /// </param>
    /// <param name="configure">Chooses the backend (<see cref="TestDatabaseOptions.UseServer"/>) and context options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The database, with the model's tables.</returns>
    public static async Task<TestDatabase<TContext>> CreateAsync(
        Action<IServiceCollection> configureServices,
        Action<TestDatabaseOptions>? configure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configureServices);

        var options = new TestDatabaseOptions();
        configure?.Invoke(options);

        SqliteConnection? keepAlive = null;
        string connectionString;
        Action<DbContextOptionsBuilder> useDatabase;

        if (options.ServerConnectionString is { } server)
        {
            connectionString = WithUniqueDatabase(server);
            var useProvider = options.UseProvider!;
            useDatabase = builder => useProvider(builder, connectionString);
        }
        else
        {
            // A named in-memory database with a shared cache: every context opens its own connection, so parallel
            // operations work, and the database lives while one connection is open.
            connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = $"zonit-test-{Guid.NewGuid():N}",
                Mode = SqliteOpenMode.Memory,
                Cache = SqliteCacheMode.Shared,
            }.ToString();

            keepAlive = new SqliteConnection(connectionString);
            await keepAlive.OpenAsync(cancellationToken).ConfigureAwait(false);
            useDatabase = builder => builder.UseSqlite(connectionString);
        }

        var services = new ServiceCollection();
        services.AddLogging();
        configureServices(services);

        // Replace how the app configures the context (provider, connection, its interceptors), keep the rest.
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContextFactory<TContext>(builder =>
        {
            useDatabase(builder);
            options.Configure?.Invoke(builder);
        });

        var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var database = new TestDatabase<TContext>(root, connectionString, keepAlive);

        try
        {
            await using var context = await database.CreateContextAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await database.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return database;
    }

    /// <summary>
    /// Resolves a service from <see cref="Services"/>.
    /// </summary>
    /// <typeparam name="T">The service type.</typeparam>
    /// <returns>The service.</returns>
    public T GetRequiredService<T>() where T : notnull
        => Services.GetRequiredService<T>();

    /// <summary>
    /// Creates a context on the test database, to add data before a test or read it after one. Dispose it.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A new context.</returns>
    public Task<TContext> CreateContextAsync(CancellationToken cancellationToken = default)
        => _root.GetRequiredService<IDbContextFactory<TContext>>().CreateDbContextAsync(cancellationToken);

    /// <summary>
    /// Removes the database (a server database is dropped) and disposes the services.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;

        try
        {
            await _scope.DisposeAsync().ConfigureAwait(false);

            if (_keepAlive is null)
            {
                await using var context = await CreateContextAsync().ConfigureAwait(false);
                await context.Database.EnsureDeletedAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            await _root.DisposeAsync().ConfigureAwait(false);

            if (_keepAlive is not null)
                await _keepAlive.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The server connection string with a new database name, in place of any the string names.
    /// </summary>
    private static string WithUniqueDatabase(string serverConnectionString)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = serverConnectionString };

        // The names SQL Server and Npgsql accept for the database.
        foreach (var key in new[] { "Database", "Initial Catalog", "DB" })
            builder.Remove(key);

        builder["Database"] = $"zonit_test_{Guid.NewGuid():N}";
        return builder.ConnectionString;
    }
}
