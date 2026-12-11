using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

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

    /// <summary>
    /// The options <paramref name="contextType"/> connects with: the shared options (the <c>Database</c> section and any
    /// configuration in code) with the context's own section bound over them.
    /// </summary>
    /// <typeparam name="TOptions">The provider's options class.</typeparam>
    [RequiresUnreferencedCode("Configuration binding uses reflection.")]
    [RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
    public static TOptions For<TOptions>(IServiceProvider services, Type contextType) where TOptions : DatabaseOptions
    {
        var path = SectionOf(contextType);
        var own = services.GetService<IConfiguration>()?.GetSection(path);

        if (own is null || own.Exists() is false)
            return services.GetRequiredService<IOptions<TOptions>>().Value;

        // A new instance configured as the shared one is (every Configure action: the Database section and code), so
        // the context's keys go over it without changing the shared instance.
        var options = services.GetRequiredService<IOptionsFactory<TOptions>>().Create(Options.DefaultName);

        // A Raw connection string inherited from the shared section would win over the context's own server or
        // database, and the context would connect to the shared database without a word.
        if (string.IsNullOrWhiteSpace(options.Raw) is false && own[nameof(DatabaseOptions.Raw)] is null)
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

        // The reflection-based binder on purpose, as in DatabaseSectionBinder: generated binding would not set the
        // init-only properties of an existing instance.
        Action<IConfiguration, object?> bind = ConfigurationBinder.Bind;
        bind(own, options);

        return options;
    }
}

/// <summary>
/// Binds the provider's options class to the <c>Database</c> section of the application's configuration, read from the
/// <see cref="IConfiguration"/> service when the options are first used.
/// </summary>
/// <remarks>
/// Registered once per options class (<c>TryAddEnumerable</c>), however many contexts are registered. When the section,
/// or the configuration service, is missing it throws <see cref="DatabaseException"/>; the options are validated on
/// start, so that happens when the host starts, or at the first database use if that comes first.
/// </remarks>
[RequiresUnreferencedCode("Configuration binding uses reflection.")]
[RequiresDynamicCode("Configuration binding requires dynamic code generation.")]
internal sealed class DatabaseSectionBinder<TOptions>(IServiceProvider services) : IConfigureOptions<TOptions>
    where TOptions : DatabaseOptions
{
    /// <summary>
    /// The configuration section of the shared database settings.
    /// </summary>
    public const string SectionName = "Database";

    public void Configure(TOptions options)
    {
        var databaseSection = services.GetService<IConfiguration>()?.GetSection(SectionName);
        if (databaseSection is null || databaseSection.Exists() is false)
            throw new DatabaseException("Database configuration section not found.");

        // The reflection-based binder on purpose. This assembly binds Database:Migrations with the
        // configuration-binding source generator, which would intercept a Bind call here too, and generated binding
        // does not set the init-only properties of DatabaseOptions on an existing instance (it leaves them empty,
        // without a warning). Interceptors replace invocations only, so a delegate is not intercepted.
        Action<IConfiguration, object?> bind = ConfigurationBinder.Bind;
        bind(databaseSection, options);
    }
}
