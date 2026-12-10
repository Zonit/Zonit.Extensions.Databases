using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.SqlServer.Extensions;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// EF conventions for <see cref="Percent"/> (decimal(18,4), <c>Percent?</c> a NULL column), <see cref="Slug"/>
/// (varchar(120)) and <see cref="UserAgent"/> (varchar(512)), net10 only: the column shapes through every
/// registration, lenient reads, and explicit configuration winning over the conventions, so an existing column keeps
/// its type without a migration.
/// </summary>
public class PercentSlugUserAgentConventionTests
{
    private const string SqlServer = "Server=localhost;Database=ValueObjects;Trusted_Connection=True;TrustServerCertificate=True";

    public static TheoryData<string> Registrations => [nameof(ConventionRateContext), nameof(LoopRateContext), nameof(BaseRateContext)];

    [Theory]
    [MemberData(nameof(Registrations))]
    public void CreateScript_MapsTheColumns(string registration)
    {
        using var context = Create(registration, o => o.UseSqlServer(SqlServer));

        var script = context.Database.GenerateCreateScript();

        Assert.Contains("[Commission] decimal(18,4) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("[VatRate] decimal(18,4) NULL", script, StringComparison.Ordinal);
        Assert.Contains("[Key] varchar(120) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("[Agent] varchar(512) NOT NULL", script, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Registrations))]
    public async Task RoundTrip_KeepsNullApartFromZero(string registration)
    {
        const string agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        using var database = new SqliteTestDatabase();
        await using (var context = Create(registration, o => database.Configure(o)))
        {
            await context.Database.EnsureCreatedAsync();
            context.Set<Rate>().AddRange(
                new Rate { Id = 1, Commission = new Percent(23.5m), VatRate = null, Key = new Slug("brent-crude"), Agent = UserAgent.FromHeader(agent) },
                new Rate { Id = 2, Commission = Percent.Zero, VatRate = Percent.Zero, Key = Slug.Empty, Agent = UserAgent.Empty },
                new Rate { Id = 3, Commission = new Percent(-3.2m), VatRate = new Percent(23m), Key = new Slug("sp-500"), Agent = UserAgent.FromHeader("curl/8.4.0") });
            await context.SaveChangesAsync();
        }

        await using (var context = Create(registration, o => database.Configure(o)))
        {
            var rates = await context.Set<Rate>().AsNoTracking().OrderBy(r => r.Id).ToListAsync();

            Assert.Equal(new Percent(23.5m), rates[0].Commission);
            Assert.Null(rates[0].VatRate);
            Assert.Equal(new Slug("brent-crude"), rates[0].Key);
            Assert.Equal(agent, rates[0].Agent.Value);

            Assert.Equal(Percent.Zero, rates[1].Commission);
            Assert.Equal(Percent.Zero, rates[1].VatRate);
            Assert.Equal(Slug.Empty, rates[1].Key);
            Assert.Equal(UserAgent.Empty, rates[1].Agent);

            Assert.Equal(new Percent(-3.2m), rates[2].Commission);
            Assert.Equal(new Percent(23m), rates[2].VatRate);
            Assert.Equal("curl/8.4.0", rates[2].Agent.Value);

            // NULL stays NULL in the database too; 0 % is stored as 0, not as NULL.
            Assert.Equal(1, await context.Set<Rate>().CountAsync(r => r.VatRate == null));
        }
    }

    [Theory]
    [MemberData(nameof(Registrations))]
    public async Task LenientReads(string registration)
    {
        using var database = new SqliteTestDatabase();
        await using (var context = Create(registration, o => database.Configure(o)))
        {
            await context.Database.EnsureCreatedAsync();

            // Rows written outside the value objects.
            await context.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO Rates (Id, Commission, VatRate, Key, Agent) VALUES
                    (1, '12.34567', NULL, 'Gold', '  Mozilla/5.0 (X11; Linux x86_64) Zażółć  '),
                    (2, '0', '0', 'gold-', ''),
                    (3, '100', NULL, '', '   ')
                """);
        }

        await using (var context = Create(registration, o => database.Configure(o)))
        {
            var rates = await context.Set<Rate>().AsNoTracking().OrderBy(r => r.Id).ToListAsync();

            // A value with more than 4 decimals is rounded; a slug is never repaired; a raw header is normalized.
            Assert.Equal(new Percent(12.3457m), rates[0].Commission);
            Assert.Equal(Slug.Empty, rates[0].Key);
            Assert.Equal("Mozilla/5.0 (X11; Linux x86_64) Za????", rates[0].Agent.Value);

            Assert.Equal(Percent.Zero, rates[1].VatRate);
            Assert.Equal(Slug.Empty, rates[1].Key);
            Assert.Equal(UserAgent.Empty, rates[1].Agent);

            Assert.Equal(new Percent(100m), rates[2].Commission);
            Assert.Null(rates[2].VatRate);
            Assert.Equal(Slug.Empty, rates[2].Key);
            Assert.Equal(UserAgent.Empty, rates[2].Agent);
        }
    }

    [Theory]
    [MemberData(nameof(OverrideRegistrations))]
    public void ExplicitConfiguration_WinsOverTheConventions(string registration)
    {
        using var context = CreateOverride(registration);
        var rate = context.Model.FindEntityType(typeof(Rate))!;

        Assert.Equal("decimal(5,2)", rate.FindProperty(nameof(Rate.Commission))!.GetColumnType());
        Assert.Equal("nvarchar(200)", rate.FindProperty(nameof(Rate.Key))!.GetColumnType());
        Assert.Equal("nvarchar(512)", rate.FindProperty(nameof(Rate.Agent))!.GetColumnType());

        // The application's own converter is kept.
        Assert.Same(OverrideRates.CustomVatConverter, rate.FindProperty(nameof(Rate.VatRate))!.GetValueConverter());
        Assert.Equal("decimal(18,2)", rate.FindProperty(nameof(Rate.VatRate))!.GetColumnType());
    }

    public static TheoryData<string> OverrideRegistrations =>
    [
        nameof(OverrideRates.BeforeBaseContext),
        nameof(OverrideRates.AfterBaseContext),
        nameof(OverrideRates.ConventionContext),
        nameof(OverrideRates.LoopContext),
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingColumns_KeptThroughExplicitConfiguration_HaveNoMigrationDifferences(bool configureBeforeBase)
    {
        // Stand's existing columns: Affiliations Click.UserAgent nvarchar(max), Identity session UserAgent nvarchar(512).
        using var existing = new ExistingSchema.Context(Options<ExistingSchema.Context>(o => o.UseSqlServer(SqlServer)));
        using var mapped = new ValueObjectSchema.KeptContext(
            Options<ValueObjectSchema.KeptContext>(o => o.UseSqlServer(SqlServer)),
            configureBeforeBase);

        var differences = existing.GetService<IMigrationsModelDiffer>().GetDifferences(RelationalModel(existing), RelationalModel(mapped));

        Assert.Empty(differences);
    }

    [Fact]
    public void ExistingColumns_WithoutExplicitConfiguration_WouldBeAltered()
    {
        // Control: the comparison above notices the convention's varchar(512) on columns that exist as nvarchar.
        using var existing = new ExistingSchema.Context(Options<ExistingSchema.Context>(o => o.UseSqlServer(SqlServer)));
        using var mapped = new ValueObjectSchema.ConventionOnlyContext(Options<ValueObjectSchema.ConventionOnlyContext>(o => o.UseSqlServer(SqlServer)));

        var differences = existing.GetService<IMigrationsModelDiffer>().GetDifferences(RelationalModel(existing), RelationalModel(mapped));

        Assert.Equal(
            ["Clicks.UserAgent: varchar(512)", "Sessions.UserAgent: varchar(512)"],
            differences.OfType<AlterColumnOperation>().Select(o => $"{o.Table}.{o.Name}: {o.ColumnType}").Order());
        Assert.Equal(2, differences.Count);
    }

    private static IRelationalModel RelationalModel(DbContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    private static DbContext Create(string registration, Action<DbContextOptionsBuilder> configure)
        => registration switch
        {
            nameof(ConventionRateContext) => new ConventionRateContext(Options<ConventionRateContext>(configure)),
            nameof(LoopRateContext) => new LoopRateContext(Options<LoopRateContext>(configure)),
            nameof(BaseRateContext) => new BaseRateContext(Options<BaseRateContext>(configure)),
            _ => throw new ArgumentOutOfRangeException(nameof(registration)),
        };

    private static DbContext CreateOverride(string registration)
    {
        void SqlServerOptions(DbContextOptionsBuilder o) => o.UseSqlServer(SqlServer);

        return registration switch
        {
            nameof(OverrideRates.BeforeBaseContext) => new OverrideRates.BeforeBaseContext(Options<OverrideRates.BeforeBaseContext>(SqlServerOptions)),
            nameof(OverrideRates.AfterBaseContext) => new OverrideRates.AfterBaseContext(Options<OverrideRates.AfterBaseContext>(SqlServerOptions)),
            nameof(OverrideRates.ConventionContext) => new OverrideRates.ConventionContext(Options<OverrideRates.ConventionContext>(SqlServerOptions)),
            nameof(OverrideRates.LoopContext) => new OverrideRates.LoopContext(Options<OverrideRates.LoopContext>(SqlServerOptions)),
            _ => throw new ArgumentOutOfRangeException(nameof(registration)),
        };
    }

    private static DbContextOptions<TContext> Options<TContext>(Action<DbContextOptionsBuilder> configure) where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        configure(builder);
        return builder.Options;
    }

    // === Model ===

    public class Rate
    {
        public int Id { get; set; }

        public Percent Commission { get; set; }

        public Percent? VatRate { get; set; }

        public Slug Key { get; set; }

        public UserAgent Agent { get; set; }
    }

    private static void MapRates(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Rate>(e =>
        {
            e.ToTable("Rates");
            e.Property(r => r.Id).ValueGeneratedNever();
        });

    /// <summary>Configured by convention only (<c>ConfigureConventions</c>).</summary>
    public class ConventionRateContext(DbContextOptions<ConventionRateContext> options) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.UseZonitValueObjectConventions();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => MapRates(modelBuilder);
    }

    /// <summary>Configured by the property loop only (<c>UseZonitValueObjects</c> in OnModelCreating).</summary>
    public class LoopRateContext(DbContextOptions<LoopRateContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            MapRates(modelBuilder);
            modelBuilder.Entity<Rate>(e =>
            {
                e.Property(r => r.Commission);
                e.Property(r => r.VatRate);
                e.Property(r => r.Key);
                e.Property(r => r.Agent);
            });

            modelBuilder.UseZonitValueObjects();
        }
    }

    /// <summary>Both, as <see cref="DatabaseContextBase{TContext}"/> does.</summary>
    public class BaseRateContext(DbContextOptions<BaseRateContext> options) : DatabaseContextBase<BaseRateContext>(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            MapRates(modelBuilder);
            base.OnModelCreating(modelBuilder);
        }
    }

    /// <summary>
    /// Every column configured explicitly by the application, in each place it can be written.
    /// </summary>
    public static class OverrideRates
    {
        public static readonly ValueConverter<Percent, decimal> CustomVatConverter = new(v => v.Value, v => new Percent(v));

        public static void Configure(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Rate>(e =>
            {
                e.Property(r => r.Commission).HasPrecision(5, 2);
                e.Property(r => r.VatRate).HasConversion(CustomVatConverter).HasPrecision(18, 2);
                e.Property(r => r.Key).IsUnicode().HasMaxLength(200);
                e.Property(r => r.Agent).IsUnicode();
            });

        public class BeforeBaseContext(DbContextOptions<BeforeBaseContext> options) : DatabaseContextBase<BeforeBaseContext>(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                MapRates(modelBuilder);
                Configure(modelBuilder);
                base.OnModelCreating(modelBuilder);
            }
        }

        public class AfterBaseContext(DbContextOptions<AfterBaseContext> options) : DatabaseContextBase<AfterBaseContext>(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                MapRates(modelBuilder);
                base.OnModelCreating(modelBuilder);
                Configure(modelBuilder);
            }
        }

        public class ConventionContext(DbContextOptions<ConventionContext> options) : DbContext(options)
        {
            protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
                => configurationBuilder.UseZonitValueObjectConventions();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                MapRates(modelBuilder);
                Configure(modelBuilder);
            }
        }

        public class LoopContext(DbContextOptions<LoopContext> options) : DbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                MapRates(modelBuilder);
                Configure(modelBuilder);
                modelBuilder.UseZonitValueObjects();
            }
        }
    }

    /// <summary>
    /// The schema as it exists before the switch to <see cref="UserAgent"/>: plain string columns.
    /// </summary>
    public static class ExistingSchema
    {
        public class Click
        {
            public int Id { get; set; }

            public string UserAgent { get; set; } = string.Empty;
        }

        public class Session
        {
            public int Id { get; set; }

            public string UserAgent { get; set; } = string.Empty;
        }

        public class Context(DbContextOptions<Context> options) : DbContext(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Click>().ToTable("Clicks");
                modelBuilder.Entity<Session>(e =>
                {
                    e.ToTable("Sessions");
                    e.Property(s => s.UserAgent).HasMaxLength(512);
                });
            }
        }
    }

    /// <summary>
    /// The same tables with <see cref="UserAgent"/> properties on a <see cref="DatabaseContextBase{TContext}"/>.
    /// </summary>
    public static class ValueObjectSchema
    {
        public class Click
        {
            public int Id { get; set; }

            public UserAgent UserAgent { get; set; }
        }

        public class Session
        {
            public int Id { get; set; }

            public UserAgent UserAgent { get; set; }
        }

        /// <summary>
        /// Keeps the existing columns as the README shows: explicit configuration, before or after the base call.
        /// </summary>
        public class KeptContext(DbContextOptions<KeptContext> options, bool configureBeforeBase)
            : DatabaseContextBase<KeptContext>(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Click>().ToTable("Clicks");
                modelBuilder.Entity<Session>().ToTable("Sessions");

                if (configureBeforeBase)
                    KeepExistingColumns(modelBuilder);

                base.OnModelCreating(modelBuilder);

                if (!configureBeforeBase)
                    KeepExistingColumns(modelBuilder);
            }

            // Model caching: one model per configuration order.
            protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
                => optionsBuilder.ReplaceService<IModelCacheKeyFactory, OrderCacheKeyFactory>();

            private static void KeepExistingColumns(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Click>().Property(c => c.UserAgent).HasColumnType("nvarchar(max)");
                modelBuilder.Entity<Session>().Property(s => s.UserAgent).IsUnicode();
            }

            public bool ConfigureBeforeBase => configureBeforeBase;
        }

        public sealed class OrderCacheKeyFactory : IModelCacheKeyFactory
        {
            public object Create(DbContext context, bool designTime)
                => (context.GetType(), ((KeptContext)context).ConfigureBeforeBase, designTime);
        }

        /// <summary>No explicit configuration: the conventions alone.</summary>
        public class ConventionOnlyContext(DbContextOptions<ConventionOnlyContext> options)
            : DatabaseContextBase<ConventionOnlyContext>(options)
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Click>().ToTable("Clicks");
                modelBuilder.Entity<Session>().ToTable("Sessions");
                base.OnModelCreating(modelBuilder);
            }
        }
    }
}
