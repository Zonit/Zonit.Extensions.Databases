using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Zonit.Extensions.Databases.SqlServer.Migrations;

/// <summary>
/// Binds <see cref="DatabaseMigrationOptions"/> to the <c>Database:Migrations</c> configuration section.
/// </summary>
/// <remarks>
/// It is a post-configure step, so a value in configuration overrides <c>ConfigureDatabaseMigrations</c> whatever the
/// registration order. The binding is source-generated (<c>EnableConfigurationBindingGenerator</c>): no reflection, so
/// it stays trim and AOT safe. A value that does not convert throws <see cref="InvalidOperationException"/> naming the
/// key; a value that converts but is out of range is left to <see cref="DatabaseMigrationOptionsValidator"/>.
/// </remarks>
internal sealed class DatabaseMigrationConfiguration(IConfiguration? configuration) : IPostConfigureOptions<DatabaseMigrationOptions>
{
    public void PostConfigure(string? name, DatabaseMigrationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        configuration?.GetSection(DatabaseMigrationOptions.SectionName).Bind(options);
    }
}
