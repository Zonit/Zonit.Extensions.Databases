using Microsoft.EntityFrameworkCore;

namespace Zonit.Extensions.Databases.Testing;

/// <summary>
/// Where a <see cref="TestDatabase{TContext}"/> runs: SQLite in memory unless <see cref="UseServer"/> names a server.
/// </summary>
public sealed class TestDatabaseOptions
{
    internal string? ServerConnectionString { get; private set; }

    internal Action<DbContextOptionsBuilder, string>? UseProvider { get; private set; }

    internal Action<DbContextOptionsBuilder>? Configure { get; private set; }

    /// <summary>
    /// Runs the tests on a real server: the helper creates a database with a unique name on it, builds the model's
    /// tables there and drops the database at the end. A database the connection string names is never used.
    /// </summary>
    /// <param name="connectionString">
    /// A connection string to the server. <see langword="null"/> or empty keeps SQLite in memory, so a test can
    /// read it from an environment variable that only some machines set.
    /// </param>
    /// <param name="useProvider">
    /// Sets the provider with the connection string to the created database, for example
    /// <c>(builder, connectionString) =&gt; builder.UseSqlServer(connectionString)</c> or
    /// <c>(builder, connectionString) =&gt; builder.UseNpgsql(connectionString)</c>.
    /// </param>
    /// <returns>These options.</returns>
    public TestDatabaseOptions UseServer(string? connectionString, Action<DbContextOptionsBuilder, string> useProvider)
    {
        ArgumentNullException.ThrowIfNull(useProvider);

        ServerConnectionString = string.IsNullOrWhiteSpace(connectionString) ? null : connectionString;
        UseProvider = ServerConnectionString is null ? null : useProvider;
        return this;
    }

    /// <summary>
    /// Adds to the context options on any backend, for example logging or an interceptor. The registration of the
    /// app's context is replaced, so its own options do not apply.
    /// </summary>
    /// <param name="configure">Configures the context options.</param>
    /// <returns>These options.</returns>
    public TestDatabaseOptions ConfigureContext(Action<DbContextOptionsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);

        Configure += configure;
        return this;
    }
}
