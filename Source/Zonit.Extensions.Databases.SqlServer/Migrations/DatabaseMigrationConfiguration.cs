using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// Reads <see cref="DatabaseMigrationOptions"/> from the <c>Database:Migrations</c> configuration section.
/// </summary>
/// <remarks>
/// It is a post-configure step, so a value in configuration overrides <c>ConfigureDatabaseMigrations</c> whatever the
/// registration order. The two keys are parsed by hand: no reflection-based binder, so it stays trim and AOT safe.
/// </remarks>
internal sealed class DatabaseMigrationConfiguration(IConfiguration? configuration) : IPostConfigureOptions<DatabaseMigrationOptions>
{
    public void PostConfigure(string? name, DatabaseMigrationOptions options)
    {
        if (configuration is null)
            return;

        var section = configuration.GetSection(DatabaseMigrationOptions.SectionName);

        var mode = section[nameof(DatabaseMigrationOptions.Mode)];
        if (!string.IsNullOrWhiteSpace(mode))
        {
            if (!Enum.TryParse<MigrationMode>(mode.Trim(), ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw Invalid(nameof(DatabaseMigrationOptions.Mode), mode, $"one of {string.Join(", ", Enum.GetNames<MigrationMode>())}");

            options.Mode = parsed;
        }

        var autoMigrate = section[nameof(DatabaseMigrationOptions.AutoMigrate)];
        if (!string.IsNullOrWhiteSpace(autoMigrate))
        {
            if (!bool.TryParse(autoMigrate.Trim(), out var parsed))
                throw Invalid(nameof(DatabaseMigrationOptions.AutoMigrate), autoMigrate, "true or false");

            options.AutoMigrate = parsed;
        }
    }

    private static InvalidOperationException Invalid(string key, string value, string expected)
        => new($"Invalid value '{value}' for configuration key '{DatabaseMigrationOptions.SectionName}:{key}'. Expected {expected}.");
}
