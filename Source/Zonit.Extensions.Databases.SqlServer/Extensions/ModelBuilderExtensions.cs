using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System;
using System.Collections.Generic;
using System.Reflection;
using Zonit.Extensions;

namespace Zonit.Extensions.Databases.SqlServer.Extensions;

/// <summary>
/// Extension methods for configuring EF Core ModelBuilder with Value Object converters.
/// </summary>
public static class ModelBuilderExtensions
{
    /// <summary>
    /// Ignores extension properties, so they need no <c>[NotMapped]</c> attribute. An extension property is a
    /// class-typed property <c>X</c> next to an <c>XId</c> property (for example <c>UserModel? User</c> and
    /// <c>Guid? UserId</c>) whose type the application does not map itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>X</c> + <c>XId</c> is also EF Core's own pattern for a reference navigation and its foreign key
    /// (<c>Post.Blog</c> + <c>Post.BlogId</c>), so a property is not ignored when its type is mapped by the application:
    /// </para>
    /// <list type="bullet">
    /// <item>an entity type with a <c>DbSet</c> property on the context;</item>
    /// <item>an entity type configured with <c>modelBuilder.Entity&lt;T&gt;()</c> or an
    /// <c>IEntityTypeConfiguration&lt;T&gt;</c> before this method runs;</item>
    /// <item>an owned type (<c>[Owned]</c>, <c>modelBuilder.Owned&lt;T&gt;()</c>, or <c>OwnsOne</c>/<c>OwnsMany</c>
    /// configured before this method runs).</item>
    /// </list>
    /// <para>
    /// A type EF Core only found through the property itself is treated as an extension model and the property is
    /// ignored, as before. <see cref="DatabaseContextBase"/> calls this method at the start of its
    /// <c>OnModelCreating</c>, so configuration written before <c>base.OnModelCreating(modelBuilder)</c> is seen.
    /// To keep a navigation the rules above do not cover, configure it explicitly (<c>HasOne</c>) after the base call;
    /// to ignore a property they keep, use <c>[NotMapped]</c> or <c>Ignore</c>.
    /// </para>
    /// <para>
    /// Up to 1.1.4 every such property was ignored, real navigations included: no foreign key was created and the
    /// navigation could not be loaded.
    /// </para>
    /// </remarks>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// // Before: Required [NotMapped] attribute
    /// public class Blog
    /// {
    ///     [NotMapped]
    ///     public UserModel? User { get; set; }
    ///     public Guid? UserId { get; set; }
    /// }
    /// 
    /// // After: No attribute needed, just call IgnoreExtensionProperties()
    /// protected override void OnModelCreating(ModelBuilder modelBuilder)
    /// {
    ///     modelBuilder.IgnoreExtensionProperties();
    ///     base.OnModelCreating(modelBuilder);
    /// }
    /// </code>
    /// </example>
    public static ModelBuilder IgnoreExtensionProperties(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            var properties = clrType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

            // Find all properties that look like extensions (PropertyName + PropertyNameId pattern)
            var propertyNames = new HashSet<string>(properties.Select(p => p.Name));

            foreach (var property in properties)
            {
                var propertyName = property.Name;

                // Check if this property has a corresponding Id property
                // e.g., "User" has "UserId", "Organization" has "OrganizationId"
                var idPropertyName = $"{propertyName}Id";

                if (propertyNames.Contains(idPropertyName))
                {
                    // This is likely an extension property - check if it's a complex type
                    var propertyType = property.PropertyType;
                    var underlyingType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;

                    // Ignore if it's a class (not a value type, not a primitive, not a built-in type) that the
                    // application does not map itself: X + XId to a mapped type is a navigation and its foreign key.
                    if (underlyingType.IsClass &&
                        underlyingType != typeof(string) &&
                        !underlyingType.IsPrimitive &&
                        !IsMappedByApplication(modelBuilder.Model, underlyingType))
                    {
                        modelBuilder.Entity(clrType).Ignore(propertyName);
                    }
                }
            }
        }

        return modelBuilder;
    }

    /// <summary>
    /// Whether <paramref name="type"/> is mapped by the application rather than only discovered by EF Core: an owned
    /// type, or an entity type added by a <c>DbSet</c> property (data annotation source) or by explicit configuration.
    /// EF Core also adds the type of every navigation-like property as an entity type, by convention; an extension
    /// model is one of those, so the convention source alone does not count.
    /// </summary>
    /// <remarks>
    /// Owned types are found as entity types too: by the time this method runs, EF Core has added the type of
    /// the property as an owned entity type when it is marked owned (<c>[Owned]</c> or <c>Owned&lt;T&gt;()</c>).
    /// </remarks>
    private static bool IsMappedByApplication(IMutableModel model, Type type)
    {
        foreach (var entityType in model.FindEntityTypes(type))
        {
            if (entityType.IsOwned())
                return true;

            if (((IConventionEntityType)entityType).GetConfigurationSource() != ConfigurationSource.Convention)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Configures table naming convention for all entities.
    /// Generates table names in format: [schema].[prefix.EntityName]
    /// </summary>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <param name="schema">The database schema (e.g., "Zonit", "dbo").</param>
    /// <param name="prefix">Optional prefix for table names (e.g., "Examples", "Blog").</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// protected override void OnModelCreating(ModelBuilder modelBuilder)
    /// {
    ///     // Tables will be: [Zonit].[Examples.Blog], [Zonit].[Examples.User]
    ///     modelBuilder.SetPrefix("Zonit", "Examples");
    ///     
    ///     // Or without prefix: [Zonit].[Blog], [Zonit].[User]
    ///     modelBuilder.SetPrefix("Zonit");
    ///     
    ///     base.OnModelCreating(modelBuilder);
    /// }
    /// </code>
    /// </example>
    public static ModelBuilder SetPrefix(this ModelBuilder modelBuilder, string schema, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var entityName = entityType.ClrType.Name;
            var tableName = string.IsNullOrWhiteSpace(prefix)
                ? entityName
                : $"{prefix}.{entityName}";

            modelBuilder.Entity(entityType.Name).ToTable(tableName, schema);
        }

        return modelBuilder;
    }

    /// <summary>
    /// Configures table naming convention with a custom naming function.
    /// </summary>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <param name="tableNameFactory">Function that generates table name from entity type.</param>
    /// <param name="schema">The database schema.</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    /// <example>
    /// <code>
    /// modelBuilder.SetPrefix(
    ///     entityType => $"App_{entityType.Name}",
    ///     schema: "dbo");
    /// </code>
    /// </example>
    public static ModelBuilder SetPrefix(
        this ModelBuilder modelBuilder,
        Func<Type, string> tableNameFactory,
        string schema)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(tableNameFactory);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var tableName = tableNameFactory(entityType.ClrType);
            modelBuilder.Entity(entityType.Name).ToTable(tableName, schema);
        }

        return modelBuilder;
    }

    /// <summary>
    /// Removed in 11.0: use <see cref="UseZonitValueObjectConventions"/> in <c>ConfigureConventions</c>.
    /// </summary>
    /// <remarks>
    /// The property loop duplicated the conventions, overwrote explicit configuration made before it, and only saw
    /// properties already in the model. <c>DatabaseContextBase</c> applies the conventions; a plain <c>DbContext</c> calls
    /// <c>configurationBuilder.UseZonitValueObjectConventions()</c> in <c>ConfigureConventions</c>, and explicit
    /// configuration in <c>OnModelCreating</c> wins over them.
    /// </remarks>
    [Obsolete("UseZonitValueObjects is removed. Call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions instead (DatabaseContextBase already does); explicit configuration in OnModelCreating wins over the conventions.", error: true)]
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public static ModelBuilder UseZonitValueObjects(this ModelBuilder modelBuilder)
        => throw new NotSupportedException(
            "UseZonitValueObjects is removed in 11.0: call configurationBuilder.UseZonitValueObjectConventions() in ConfigureConventions.");

    /// <summary>
    /// Adds the <see cref="SoftDeleteQueryFilter.Name"/> query filter (<c>DeletedAt == null</c>) to every
    /// <see cref="ISoftDeletable"/> entity type, so soft-deleted rows are hidden from queries (including
    /// <c>Find</c>, includes and the repository's reads) until a query bypasses it.
    /// </summary>
    /// <remarks>
    /// <c>DatabaseContextBase</c> already calls this (see its <c>EnableSoftDeleteFilter</c>); call it from
    /// <c>ConfigureConventions</c> of a context that does not derive from it. See
    /// <see cref="SoftDeleteQueryFilterConvention"/> for the entity types that are skipped.
    /// </remarks>
    /// <param name="configurationBuilder">The ModelConfigurationBuilder instance.</param>
    /// <returns>The ModelConfigurationBuilder instance for chaining.</returns>
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
    [System.Diagnostics.CodeAnalysis.RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
    public static ModelConfigurationBuilder UseZonitSoftDeleteFilter(this ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        configurationBuilder.Conventions.Add(_ => new SoftDeleteQueryFilterConvention());
        return configurationBuilder;
    }

    /// <summary>
    /// Configures conventions for Zonit Value Objects using EF Core 7+ ConfigureConventions.
    /// Use this in your DbContext's ConfigureConventions method for automatic configuration.
    /// </summary>
    /// <remarks>
    /// Configuration of a property in <c>OnModelCreating</c> wins over these conventions. This also maps
    /// <c>Percent</c> and <c>Percent?</c> (<c>decimal(18,4)</c>), <c>Slug</c> (<c>varchar(120)</c>) and
    /// <c>UserAgent</c> (<c>varchar(512)</c>).
    /// </remarks>
    /// <param name="configurationBuilder">The ModelConfigurationBuilder instance.</param>
    public static void UseZonitValueObjectConventions(this ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder
            .Properties<Culture>()
            .HaveConversion<CultureConverter>()
            .HaveMaxLength(10);

        configurationBuilder
            .Properties<Currency>()
            .HaveConversion<CurrencyConverter>()
            .HaveMaxLength(Currency.MaxLength);

        configurationBuilder
            .Properties<UrlSlug>()
            .HaveConversion<UrlSlugConverter>()
            .HaveMaxLength(200);

        configurationBuilder
            .Properties<Title>()
            .HaveConversion<TitleConverter>()
            .HaveMaxLength(Title.MaxLength);

        configurationBuilder
            .Properties<Description>()
            .HaveConversion<DescriptionConverter>()
            .HaveMaxLength(Description.MaxLength);

        configurationBuilder
            .Properties<Content>()
            .HaveConversion<ContentConverter>();
        // Content uses nvarchar(max) - no length limit

        configurationBuilder
            .Properties<Price>()
            .HaveConversion<PriceConverter>()
            .HavePrecision(19, 8);

        configurationBuilder
            .Properties<Money>()
            .HaveConversion<MoneyConverter>()
            .HavePrecision(19, 8);

        configurationBuilder
            .Properties<Url>()
            .HaveConversion<UrlConverter>()
            .HaveMaxLength(2048);

        configurationBuilder
            .Properties<Asset>()
            .HaveConversion<AssetBytesConverter>();
        // Asset is stored as byte[] with embedded header

        configurationBuilder
            .Properties<Color>()
            .HaveConversion<ColorConverter>()
            .HaveMaxLength(100);
        // Color stored as OKLCH string

        configurationBuilder
            .Properties<FileSize>()
            .HaveConversion<FileSizeConverter>();
        // FileSize stored as bigint (long bytes)

        configurationBuilder
            .Properties<Schedule>()
            .HaveConversion<ScheduleConverter>()
            .HaveMaxLength(Schedule.StorageSize);
        // Schedule stored as varbinary(16)

        configurationBuilder
            .Properties<IpAddress>()
            .HaveConversion<IpAddressConverter>()
            .HaveMaxLength(IpAddress.MaxLength)
            .AreUnicode(false);
        // IpAddress stored as varchar(45)

        configurationBuilder
            .Properties<Country>()
            .HaveConversion<CountryConverter>()
            .HaveMaxLength(Country.MaxLength)
            .AreFixedLength()
            .AreUnicode(false);
        // Country stored as char(2)

        // Percent and Percent?: one converter for both (EF Core never passes null to it), so a Percent? property gets a
        // NULL column with no stand-in value.
        configurationBuilder
            .Properties<Percent>()
            .HaveConversion<PercentConverter>()
            .HavePrecision(Percent.Precision, Percent.Scale);
        // Percent stored as decimal(18,4)

        configurationBuilder
            .Properties<Slug>()
            .HaveConversion<SlugConverter>()
            .HaveMaxLength(Slug.MaxLength)
            .AreUnicode(false);
        // Slug stored as varchar(120)

        configurationBuilder
            .Properties<UserAgent>()
            .HaveConversion<UserAgentConverter>()
            .HaveMaxLength(UserAgent.MaxLength)
            .AreUnicode(false);
        // UserAgent stored as varchar(512)
    }
}

/// <summary>
/// Value converter for Culture value object.
/// Handles null/empty values from database by returning default (empty) Culture.
/// </summary>
public class CultureConverter : ValueConverter<Culture, string>
{
    public CultureConverter()
        : base(
            v => v.Value,
            v => string.IsNullOrWhiteSpace(v) ? default : new Culture(v))
    {
    }
}

/// <summary>
/// Value converter for Currency value object.
/// Stores the alphabetic currency code (e.g., "USD", "PLN", "BTC") and reads it back through
/// <see cref="Currency.FromStorage"/>: null or empty reads as <see cref="Currency.Empty"/>, and a code that is
/// no longer listed reads back unchanged instead of failing the query.
/// </summary>
/// <remarks>
/// Stored rows are an archive. Since 11.0 <see cref="Currency"/> accepts only ISO 4217 and listed crypto codes as
/// input, but 1.1.x took any 2–10 letters and digits; reading through the constructor would make such a row
/// unreadable. The code writes back unchanged, so loading and re-saving the row does not rewrite it.
/// </remarks>
public class CurrencyConverter : ValueConverter<Currency, string>
{
    public CurrencyConverter()
        : base(
            v => v.Code,
            v => Currency.FromStorage(v))
    {
    }
}

/// <summary>
/// Value converter for UrlSlug value object.
/// Handles null/empty values from database by returning default (empty) UrlSlug.
/// </summary>
public class UrlSlugConverter : ValueConverter<UrlSlug, string>
{
    public UrlSlugConverter()
        : base(
            v => v.Value,
            v => string.IsNullOrWhiteSpace(v) ? default : new UrlSlug(v))
    {
    }
}

/// <summary>
/// Value converter for Title value object.
/// Reads through <see cref="Title.FromStorage"/>: null or empty reads as <see cref="Title.Empty"/>, and text an
/// earlier version accepted reads back unchanged, past <see cref="Title.MaxLength"/> too.
/// </summary>
/// <remarks>
/// The default column (<c>nvarchar(60)</c>) never holds more than 60 UTF-16 chars, which is the 11.0 limit. A column
/// configured wider, or a JSON column, can hold a title 1.1.x accepted by graphemes (31 emoji = 62 chars); it reads
/// back instead of failing the query.
/// </remarks>
public class TitleConverter : ValueConverter<Title, string>
{
    public TitleConverter()
        : base(
            v => v.Value,
            v => Title.FromStorage(v))
    {
    }
}

/// <summary>
/// Value converter for Description value object.
/// Reads through <see cref="Description.FromStorage"/>: null or empty reads as <see cref="Description.Empty"/>, and
/// text an earlier version accepted reads back unchanged, past <see cref="Description.MaxLength"/> too (see
/// <see cref="TitleConverter"/>).
/// </summary>
public class DescriptionConverter : ValueConverter<Description, string>
{
    public DescriptionConverter()
        : base(
            v => v.Value,
            v => Description.FromStorage(v))
    {
    }
}

/// <summary>
/// Value converter for Content value object.
/// Handles null/empty values from database by returning default (empty) Content.
/// </summary>
public class ContentConverter : ValueConverter<Content, string>
{
    public ContentConverter()
        : base(
            v => v.Value,
            v => string.IsNullOrWhiteSpace(v) ? default : new Content(v))
    {
    }
}

/// <summary>
/// Value converter for Price value object.
/// </summary>
public class PriceConverter : ValueConverter<Price, decimal>
{
    public PriceConverter()
        : base(
            v => v.Value,
            v => new Price(v, true)) // allowNegative = true (cannot use named arguments in expression trees)
    {
    }
}

/// <summary>
/// Value converter for Money value object.
/// Money allows negative values for balances, transactions, adjustments, etc.
/// </summary>
public class MoneyConverter : ValueConverter<Money, decimal>
{
    public MoneyConverter()
        : base(
            v => v.Value,
            v => new Money(v))
    {
    }
}

/// <summary>
/// Value converter for Url value object.
/// Reads through <see cref="Url.FromStorage"/>: an absolute or a relative URL reads back as stored, past
/// <see cref="Url.MaxLength"/> (2048, the default column width, enforced on input since 11.0) too, and a value that
/// does not parse (or is empty) reads as <see cref="Url.Empty"/> instead of failing the query.
/// </summary>
/// <remarks>
/// Up to 1.1.4 the read used the absolute-only constructor, so a relative URL stored through
/// <c>Url.TryCreate</c>, the implicit conversion from <c>string</c> or the JSON reader (which accept relative URLs)
/// threw <see cref="UriFormatException"/> and failed the whole query, and a protocol-relative URL
/// (<c>//cdn.example.com/x</c>) read back as <c>file://cdn.example.com/x</c>.
/// </remarks>
public class UrlConverter : ValueConverter<Url, string>
{
    public UrlConverter()
        : base(
            v => v.Value,
            v => Read(v))
    {
    }

    private static Url Read(string value) => Url.FromStorage(value);
}

/// <summary>
/// Value converter for Asset value object.
/// Stores Asset as byte[] with embedded header (name, mimeType).
/// Format: [4 bytes: header length][UTF-8 JSON header][file data]
/// </summary>
public class AssetBytesConverter : ValueConverter<Asset, byte[]>
{
    public AssetBytesConverter()
        : base(
            v => v.ToStorageBytes(),
            v => Asset.FromStorageBytes(v))
    {
    }
}

/// <summary>
/// Value converter for Color value object.
/// Stores Color as OKLCH CSS string for full precision.
/// Example: "oklch(65% 0.15 250)" or "oklch(65% 0.15 250 / 0.5)" with alpha.
/// </summary>
public class ColorConverter : ValueConverter<Color, string>
{
    public ColorConverter()
        : base(
            v => v.CssOklch,
            v => string.IsNullOrWhiteSpace(v) ? Color.Transparent : Color.Parse(v, null))
    {
    }
}

/// <summary>
/// Value converter for <see cref="FileSize"/> value object.
/// Stores the size as <c>long</c> (bytes) — maps to SQL <c>bigint</c>.
/// </summary>
public class FileSizeConverter : ValueConverter<FileSize, long>
{
    public FileSizeConverter()
        : base(
            v => v.Bytes,
            v => v < 0 ? FileSize.Zero : new FileSize(v))
    {
    }
}

/// <summary>
/// Value converter for <see cref="Schedule"/> value object.
/// Stores the schedule as a fixed 16-byte binary blob — maps to SQL <c>varbinary(16)</c>.
/// Empty/short blobs deserialize to <see cref="Schedule.Empty"/>.
/// </summary>
public class ScheduleConverter : ValueConverter<Schedule, byte[]>
{
    public ScheduleConverter()
        : base(
            v => v.ToBytes(),
            v => Schedule.FromBytes(v))
    {
    }
}

/// <summary>
/// Value converter for <see cref="IpAddress"/>. Stores the canonical text form, mapped to
/// <c>varchar(45)</c>. Reads leniently: a value that does not parse (or is empty) reads as
/// <see cref="IpAddress.Empty"/> instead of failing the query.
/// </summary>
public class IpAddressConverter : ValueConverter<IpAddress, string>
{
    public IpAddressConverter()
        : base(
            v => v.Value,
            v => Read(v))
    {
    }

    private static IpAddress Read(string? value)
        => IpAddress.TryCreate(value, out var address) ? address : IpAddress.Empty;
}

/// <summary>
/// Value converter for <see cref="Country"/>. Stores the ISO 3166-1 alpha-2 code, mapped to
/// <c>char(2)</c>. Reads leniently: an unknown or invalid code reads as <see cref="Country.Empty"/> instead of failing
/// the query. An empty value comes back from a <c>char(2)</c> column padded to two spaces; that also reads as
/// <see cref="Country.Empty"/>.
/// </summary>
public class CountryConverter : ValueConverter<Country, string>
{
    public CountryConverter()
        : base(
            v => v.Value,
            v => Read(v))
    {
    }

    private static Country Read(string? value)
        => Country.TryCreate(value, out var country) ? country : Country.Empty;
}

/// <summary>
/// Value converter for <see cref="Percent"/>. Stores <see cref="Percent.Value"/> (percent units),
/// mapped to <c>decimal(18,4)</c> (<see cref="Percent.Precision"/>, <see cref="Percent.Scale"/>). Serves
/// <c>Percent</c> and <c>Percent?</c> alike: EF Core never passes null to a converter, so a <c>Percent?</c> property is a
/// NULL column, with no stand-in value. The constructor never throws; a value with more than 4 decimals is rounded.
/// </summary>
public class PercentConverter : ValueConverter<Percent, decimal>
{
    public PercentConverter()
        : base(
            v => v.Value,
            v => new Percent(v))
    {
    }
}

/// <summary>
/// Value converter for <see cref="Slug"/>. Stores the slug, mapped to <c>varchar(120)</c>. Reads
/// leniently: a stored value that is not a valid slug (<c>"Gold"</c>, a trailing space) reads as
/// <see cref="Slug.Empty"/> instead of failing the query; nothing is repaired.
/// </summary>
public class SlugConverter : ValueConverter<Slug, string>
{
    public SlugConverter()
        : base(
            v => v.Value,
            v => Read(v))
    {
    }

    private static Slug Read(string value)
        => Slug.TryCreate(value, out var slug) ? slug : Slug.Empty;
}

/// <summary>
/// Value converter for <see cref="UserAgent"/>. Stores the normalized header, mapped to
/// <c>varchar(512)</c>. Reads through <see cref="UserAgent.FromHeader(string)"/>, which is lenient and idempotent:
/// a normalized value comes back unchanged, and a raw header written before the column held a <c>UserAgent</c> is
/// normalized instead of failing the query.
/// </summary>
public class UserAgentConverter : ValueConverter<UserAgent, string>
{
    public UserAgentConverter()
        : base(
            v => v.Value,
            v => UserAgent.FromHeader(v))
    {
    }
}
