namespace Zonit.Extensions;

/// <summary>
/// How the pending EF Core migrations of a context are applied when the application starts.
/// </summary>
/// <remarks>
/// <para>
/// Set it per context with <see cref="ContextMigrationOptions.Mode"/>, or for every context with
/// <see cref="DatabaseMigrationOptions.Mode"/>. The default is <see cref="Gated"/>.
/// </para>
/// <para>
/// In every mode a migration first checks for pending migrations, concurrently with the other contexts, and is done
/// if there are none. Otherwise it applies them in its database's turn. Migrations of one database (server and
/// database name of the connection) run one at a time, in registration order. Different databases migrate in parallel.
/// </para>
/// </remarks>
public enum MigrationMode
{
    /// <summary>
    /// The default. The host starts at once (an ASP.NET Core app listens immediately) and the migration starts when the
    /// host starts, but every database use of that context waits until its migration has been applied, so the
    /// application never runs against an old schema. Each context waits only for its own migration. If the migration
    /// fails, every waiting and later use of the context throws <see cref="DatabaseMigrationException"/> and the
    /// application is stopped.
    /// </summary>
    /// <remarks>
    /// The wait sits in a connection interceptor that <c>AddDbSqlServer</c>/<c>AddDbContextSqlServer</c> and
    /// <c>AddDbPostgreSql</c>/<c>AddDbContextPostgreSql</c> add to the context options. A context whose options are built elsewhere needs
    /// <see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>; without it the migration falls back to
    /// <see cref="Blocking"/>. Design-time tools (<c>dotnet ef</c>) neither wait nor trigger the migration: they manage
    /// the schema themselves.
    /// <para>
    /// Each context opens as soon as its own migration is done: right after the check when nothing is pending.
    /// </para>
    /// </remarks>
    Gated,

    /// <summary>
    /// The migration completes before any hosted service starts, and so before an ASP.NET Core app serves requests.
    /// A failure aborts startup. The migrations of all blocking contexts start together, so startup waits for the
    /// slowest database rather than for the sum of all migrations.
    /// </summary>
    Blocking,

    /// <summary>
    /// The migration runs in a background service. Nothing waits for it, so the application may use the old schema
    /// while it runs. A failure stops the host. This was the default before 1.1.4.
    /// </summary>
    Background,
}
