namespace Zonit.Extensions;

/// <summary>
/// How the pending EF Core migrations of a context are applied when the application starts.
/// </summary>
/// <remarks>
/// Set it per context with <see cref="MigrationOptions.Mode"/>, or for every context with
/// <see cref="DatabaseMigrationOptions.Mode"/>. The default is <see cref="Gated"/>.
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
    /// The wait sits in a connection interceptor that <c>AddDbSqlServer</c> and <c>AddDbContextSqlServer</c> add to
    /// the context options. A context whose options are built elsewhere needs
    /// <see cref="MigrationGateExtensions.AddMigrationGate{TContext}"/>; without it the migration falls back to
    /// <see cref="Blocking"/>. Design-time tools (<c>dotnet ef</c>) neither wait nor trigger the migration: they manage
    /// the schema themselves.
    /// <para>
    /// In every mode, migrations run one at a time within the process, across all contexts, in registration order.
    /// Contexts that share a database never migrate it concurrently. In this mode each context opens as soon as its own
    /// migration has been applied.
    /// </para>
    /// </remarks>
    Gated,

    /// <summary>
    /// The migration completes before any hosted service starts, and so before an ASP.NET Core app serves requests.
    /// A failure aborts startup.
    /// </summary>
    Blocking,

    /// <summary>
    /// The migration runs in a background service. Nothing waits for it, so the application may use the old schema
    /// while it runs. A failure stops the host. This was the default before 1.1.4.
    /// </summary>
    Background,
}
