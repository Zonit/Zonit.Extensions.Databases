using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.SqlServer;

/// <summary>
/// The <see cref="DatabaseOptions"/> one context connects with: the shared <c>Database</c> section, with the context's
/// own <c>Database:Contexts:{ContextName}</c> section over it, key by key.
/// </summary>
internal static class ContextDatabaseOptions
{
    /// <summary>
    /// The section, under <c>Database</c>, that holds the settings of single contexts.
    /// </summary>
    public const string ContextsSection = "Contexts";

    /// <summary>
    /// The connection keys that <see cref="DatabaseOptions.Raw"/> overrides.
    /// </summary>
    private static readonly string[] BuiltConnectionKeys =
        [nameof(DatabaseOptions.Server), nameof(DatabaseOptions.Port), nameof(DatabaseOptions.Name),
         nameof(DatabaseOptions.User), nameof(DatabaseOptions.Password), nameof(DatabaseOptions.Parameters)];

    /// <summary>
    /// The name of the context's section: the type name of the context, for example <c>MarketDbContext</c>.
    /// </summary>
    public static string NameOf(Type contextType) => contextType.Name;

    /// <summary>
    /// The path of the context's section, for example <c>Database:Contexts:MarketDbContext</c>.
    /// </summary>
    public static string SectionOf(Type contextType) => $"Database:{ContextsSection}:{NameOf(contextType)}";

    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    public static DatabaseOptions For(IServiceProvider services, Type contextType)
    {
        var shared = services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var path = SectionOf(contextType);
        var own = services.GetService<IConfiguration>()?.GetSection(path);

        if (own is null || own.Exists() is false)
            return shared;

        // A Raw connection string inherited from the shared section would win over the context's own server or
        // database, and the context would connect to the shared database without a word.
        if (string.IsNullOrWhiteSpace(shared.Raw) is false && own[nameof(DatabaseOptions.Raw)] is null)
        {
            var overridden = BuiltConnectionKeys.Where(key => own.GetSection(key).Exists()).ToArray();
            if (overridden.Length > 0)
            {
                throw new DatabaseException(
                    $"{path} sets {string.Join(", ", overridden)}, but the shared Database section has a Raw connection " +
                    $"string, which wins over them. Set {path}:Raw to the context's connection string, or replace the " +
                    "shared Raw with Server, Name and the other settings.");
            }
        }

        var options = Copy(shared);

        // The reflection-based binder on purpose, as in AddDbOptionsSqlServer: generated binding would not set the
        // init-only properties of an existing instance.
        Action<IConfiguration, object?> bind = ConfigurationBinder.Bind;
        bind(own, options);

        return options;
    }

    /// <summary>
    /// A copy of every property (a test checks that the list is complete).
    /// </summary>
    internal static DatabaseOptions Copy(DatabaseOptions options) => new()
    {
        Raw = options.Raw,
        Server = options.Server,
        Port = options.Port,
        Name = options.Name,
        User = options.User,
        Password = options.Password,
        Parameters = options.Parameters,
        CompatibilityLevel = options.CompatibilityLevel,
    };
}
