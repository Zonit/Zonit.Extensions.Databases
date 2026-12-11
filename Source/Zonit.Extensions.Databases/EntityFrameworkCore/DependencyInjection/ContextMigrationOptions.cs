using Zonit.Extensions.Databases.Migrations;

namespace Zonit.Extensions;

/// <summary>
/// Startup-migration settings of one context, passed to <c>AddDbSqlServer&lt;TContext&gt;(options =&gt; ...)</c> or
/// <c>AddDbPostgreSql&lt;TContext&gt;(options =&gt; ...)</c>.
/// </summary>
/// <remarks>
/// For each setting, a value set here wins over the global <see cref="DatabaseMigrationOptions"/> (set with
/// <see cref="DatabaseServiceCollectionExtensions.ConfigureDatabaseMigrations"/> or in configuration under
/// <c>Database:Migrations</c>), which wins over the built-in default. The settings are resolved when the host starts,
/// so the order in which the host and the plugins register services does not matter. A setting left unset here
/// follows the global value.
/// </remarks>
public sealed class ContextMigrationOptions
{
    private bool? _autoMigrate;

    /// <summary>
    /// Whether pending EF Core migrations of this context are applied on startup. When not set, the global
    /// <see cref="DatabaseMigrationOptions.AutoMigrate"/> applies (default: <see langword="true"/>).
    /// </summary>
    /// <remarks>
    /// Reading it returns the value set on this instance, or <see langword="true"/> when none was set.
    /// <see langword="false"/> registers no startup migration for the context at all.
    /// </remarks>
    public bool AutoMigrate
    {
        get => _autoMigrate ?? true;
        set => _autoMigrate = value;
    }

    /// <summary>
    /// How the migrations of this context are applied on startup. <see langword="null"/> (the default) follows the
    /// global <see cref="DatabaseMigrationOptions.Mode"/>, whose default is <see cref="MigrationMode.Gated"/>.
    /// </summary>
    /// <remarks>
    /// A value that is not a <see cref="MigrationMode"/> member fails validation
    /// (<see cref="Microsoft.Extensions.Options.OptionsValidationException"/>) when the host starts.
    /// </remarks>
    public MigrationMode? Mode { get; set; }

    /// <summary>
    /// <see cref="AutoMigrate"/> if it was set on this instance.
    /// </summary>
    internal bool? ExplicitAutoMigrate => _autoMigrate;
}
