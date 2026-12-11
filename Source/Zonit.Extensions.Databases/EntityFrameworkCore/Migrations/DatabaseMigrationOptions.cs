namespace Zonit.Extensions;

/// <summary>
/// Startup-migration defaults for every context registered with <c>AddDbSqlServer</c>, <c>AddDbPostgreSql</c> or
/// <c>AddDbMigration</c>. Set them with
/// <see cref="DatabaseServiceCollectionExtensions.ConfigureDatabaseMigrations"/> or in configuration under
/// <see cref="SectionName"/> (<c>Database:Migrations:Mode</c>, <c>Database:Migrations:AutoMigrate</c>).
/// </summary>
/// <remarks>
/// <para>
/// For each setting, a value set for the context (<see cref="ContextMigrationOptions"/>) wins over this global value,
/// which wins over the built-in default.
/// </para>
/// <para>
/// The settings are read when the host starts, or on the first database use of the context if that comes first.
/// The order in which the host and the plugins register their services does not matter.
/// </para>
/// <para>
/// A value in configuration overrides the value set in code. A change after the settings have been read takes effect
/// at the next start.
/// </para>
/// </remarks>
public sealed class DatabaseMigrationOptions
{
    /// <summary>
    /// The configuration section these options are read from: <c>Database:Migrations</c>.
    /// </summary>
    public const string SectionName = "Database:Migrations";

    /// <summary>
    /// How migrations are applied. Default: <see cref="MigrationMode.Gated"/>.
    /// </summary>
    /// <remarks>
    /// A value that is not a <see cref="MigrationMode"/> member (for example <c>7</c> in configuration) fails validation
    /// (<see cref="Microsoft.Extensions.Options.OptionsValidationException"/>) when the host starts.
    /// </remarks>
    public MigrationMode Mode { get; set; } = MigrationMode.Gated;

    /// <summary>
    /// Whether pending migrations are applied on startup. Default: <see langword="true"/>.
    /// </summary>
    public bool AutoMigrate { get; set; } = true;
}
