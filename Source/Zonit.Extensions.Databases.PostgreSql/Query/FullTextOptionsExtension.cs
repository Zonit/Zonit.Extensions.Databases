using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Zonit.Extensions.Databases.PostgreSql;

/// <summary>
/// Carries the context's text search configuration in its options, where the query builder reads it when a full-text
/// condition is translated. It adds no services.
/// </summary>
internal sealed class FullTextOptionsExtension(string configuration) : IDbContextOptionsExtension
{
    private DbContextOptionsExtensionInfo? _info;

    public string Configuration { get; } = configuration;

    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(FullTextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        private new FullTextOptionsExtension Extension => (FullTextOptionsExtension)base.Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => $"FullTextConfiguration={Extension.Configuration} ";

        // The configuration only changes the SQL the query builder writes, not EF Core's services.
        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["Zonit:FullTextConfiguration"] = Extension.Configuration;
    }
}
