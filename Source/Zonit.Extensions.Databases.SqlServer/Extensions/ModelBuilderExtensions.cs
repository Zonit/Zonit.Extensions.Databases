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
    /// Sets the value converter and column facets on every Zonit Value Object property already in the model.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Prefer <see cref="UseZonitValueObjectConventions"/> in <c>ConfigureConventions</c> (what
    /// <c>DatabaseContextBase</c> does). This method is not needed with it, and it is not called by
    /// <c>DatabaseContextBase</c>.
    /// </para>
    /// <para>
    /// This method only sees properties the model already contains (value objects are structs that EF Core cannot map
    /// without a converter, so they must have been configured explicitly), and it overwrites the converter, max length
    /// and precision configured on them before the call. <c>Percent</c>, <c>Slug</c> and <c>UserAgent</c> are the
    /// exception: they are mapped with the convention configuration source, so explicit configuration of such a property
    /// (a converter, a length, Unicode, a precision, a column type) wins, whether it is written before or after this call.
    /// </para>
    /// </remarks>
    /// <param name="modelBuilder">The ModelBuilder instance.</param>
    /// <returns>The ModelBuilder instance for chaining.</returns>
    public static ModelBuilder UseZonitValueObjects(this ModelBuilder modelBuilder)
    {
        // Configure Culture converter
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(Culture))
                {
                    property.SetValueConverter(new CultureConverter());
                    property.SetMaxLength(10);
                }
                else if (property.ClrType == typeof(Currency))
                {
                    property.SetValueConverter(new CurrencyConverter());
                    property.SetMaxLength(Currency.MaxLength);
                }
                else if (property.ClrType == typeof(UrlSlug))
                {
                    property.SetValueConverter(new UrlSlugConverter());
                    property.SetMaxLength(200);
                }
                else if (property.ClrType == typeof(Title))
                {
                    property.SetValueConverter(new TitleConverter());
                    property.SetMaxLength(Title.MaxLength);
                }
                else if (property.ClrType == typeof(Description))
                {
                    property.SetValueConverter(new DescriptionConverter());
                    property.SetMaxLength(Description.MaxLength);
                }
                else if (property.ClrType == typeof(Content))
                {
                    property.SetValueConverter(new ContentConverter());
                    // Content uses nvarchar(max) - no length limit
                }
                else if (property.ClrType == typeof(Price))
                {
                    property.SetValueConverter(new PriceConverter());
                    property.SetPrecision(19);
                    property.SetScale(8);
                }
                else if (property.ClrType == typeof(Money))
                {
                    property.SetValueConverter(new MoneyConverter());
                    property.SetPrecision(19);
                    property.SetScale(8);
                }
                else if (property.ClrType == typeof(Url))
                {
                    property.SetValueConverter(new UrlConverter());
                    property.SetMaxLength(2048); // Standard max URL length
                }
                else if (property.ClrType == typeof(Asset))
                {
                    property.SetValueConverter(new AssetBytesConverter());
                    // Asset is stored as byte[] with embedded header
                }
                else if (property.ClrType == typeof(Color))
                {
                    property.SetValueConverter(new ColorConverter());
                    property.SetMaxLength(100); // OKLCH format with alpha
                }
                else if (property.ClrType == typeof(FileSize))
                {
                    property.SetValueConverter(new FileSizeConverter());
                    // FileSize stored as bigint (long bytes)
                }
                else if (property.ClrType == typeof(Schedule))
                {
                    property.SetValueConverter(new ScheduleConverter());
                    property.SetMaxLength(Schedule.StorageSize); // 16 bytes binary
                }
#if NET10_0_OR_GREATER
                else if (property.ClrType == typeof(IpAddress))
                {
                    property.SetValueConverter(new IpAddressConverter());
                    property.SetMaxLength(IpAddress.MaxLength); // varchar(45)
                    property.SetIsUnicode(false);
                }
                else if (property.ClrType == typeof(Country))
                {
                    property.SetValueConverter(new CountryConverter());
                    property.SetMaxLength(Country.MaxLength); // char(2)
                    property.SetIsFixedLength(true);
                    property.SetIsUnicode(false);
                }
                // Mapped since 1.1.5, by convention: explicit configuration of the property wins (see MapByConvention).
                else if (property.ClrType == typeof(Percent) || property.ClrType == typeof(Percent?))
                {
                    MapByConvention(property, new PercentConverter(), static builder =>
                    {
                        builder.HasPrecision(Percent.Precision); // decimal(18,4)
                        builder.HasScale(Percent.Scale);
                    });
                }
                else if (property.ClrType == typeof(Slug))
                {
                    MapByConvention(property, new SlugConverter(), static builder =>
                    {
                        builder.HasMaxLength(Slug.MaxLength); // varchar(120)
                        builder.IsUnicode(false);
                    });
                }
                else if (property.ClrType == typeof(UserAgent))
                {
                    MapByConvention(property, new UserAgentConverter(), static builder =>
                    {
                        builder.HasMaxLength(UserAgent.MaxLength); // varchar(512)
                        builder.IsUnicode(false);
                    });
                }
#endif
            }
        }

        return modelBuilder;
    }

#if NET10_0_OR_GREATER
    /// <summary>
    /// Maps a property of a value object added in 1.1.5 (<see cref="Percent"/>, <see cref="Slug"/>,
    /// <see cref="UserAgent"/>) with the convention configuration source, so what the application configures
    /// explicitly (a converter, a length, Unicode, a precision, a column type) wins, whether it is written before or
    /// after <c>base.OnModelCreating</c>. A property that already has a converter, from
    /// <see cref="UseZonitValueObjectConventions"/> or from the application, is left as it is.
    /// </summary>
    private static void MapByConvention(
        IMutableProperty property,
        ValueConverter converter,
        Action<IConventionPropertyBuilder> configureColumn)
    {
        if (property.GetValueConverter() is not null || property.GetProviderClrType() is not null)
            return;

        var builder = ((IConventionProperty)property).Builder;
        if (builder.HasConversion(converter) is not null)
            configureColumn(builder);
    }
#endif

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
    /// Configuration of a property in <c>OnModelCreating</c> wins over these conventions. On net10.0 this also maps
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

#if NET10_0_OR_GREATER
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
#endif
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
/// Stores the alphabetic currency code (e.g., "USD", "PLN", "BTC").
/// Handles null/empty values from database by returning default (empty) Currency.
/// </summary>
public class CurrencyConverter : ValueConverter<Currency, string>
{
    public CurrencyConverter()
        : base(
            v => v.Code,
            v => string.IsNullOrWhiteSpace(v) ? default : new Currency(v))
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
/// Handles null/empty values from database by returning default (empty) Title.
/// </summary>
public class TitleConverter : ValueConverter<Title, string>
{
    public TitleConverter()
        : base(
            v => v.Value,
            v => string.IsNullOrWhiteSpace(v) ? default : new Title(v))
    {
    }
}

/// <summary>
/// Value converter for Description value object.
/// Handles null/empty values from database by returning default (empty) Description.
/// </summary>
public class DescriptionConverter : ValueConverter<Description, string>
{
    public DescriptionConverter()
        : base(
            v => v.Value,
            v => string.IsNullOrWhiteSpace(v) ? default : new Description(v))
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
/// Reads leniently, with the rule <see cref="Url.TryCreate(string, bool, out Url)"/> applies when relative
/// addresses are allowed: an absolute or a relative URL reads back as stored, and a value that does not parse (or is
/// empty) reads as <see cref="Url.Empty"/> instead of failing the query.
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

    private static Url Read(string value)
        => Url.TryCreate(value, true, out var url) ? url : Url.Empty;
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

#if NET10_0_OR_GREATER
/// <summary>
/// Value converter for <see cref="IpAddress"/> (net10.0 only). Stores the canonical text form, mapped to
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
/// Value converter for <see cref="Country"/> (net10.0 only). Stores the ISO 3166-1 alpha-2 code, mapped to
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
/// Value converter for <see cref="Percent"/> (net10.0 only). Stores <see cref="Percent.Value"/> (percent units),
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
/// Value converter for <see cref="Slug"/> (net10.0 only). Stores the slug, mapped to <c>varchar(120)</c>. Reads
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
/// Value converter for <see cref="UserAgent"/> (net10.0 only). Stores the normalized header, mapped to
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
#endif
