using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Zonit.Extensions.Databases.SqlServer.Extensions;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// EF conventions for <see cref="IpAddress"/> (varchar(45)) and <see cref="Country"/> (char(2)), net10 only: the
/// column shape, parity with an explicit configuration (Stand's Identity), and lenient reads.
/// </summary>
public class NetworkValueObjectTests
{
    private const string SqlServer = "Server=localhost;Database=ValueObjects;Trusted_Connection=True;TrustServerCertificate=True";

    public static TheoryData<string> Registrations => [nameof(ConventionVisitContext), nameof(LoopVisitContext)];

    [Theory]
    [MemberData(nameof(Registrations))]
    public void CreateScript_MapsIpAddressToVarchar45_AndCountryToChar2(string registration)
    {
        using var context = Create(registration, o => o.UseSqlServer(SqlServer));

        var script = context.Database.GenerateCreateScript();

        Assert.Contains("[Ip] varchar(45) NOT NULL", script, StringComparison.Ordinal);
        Assert.Contains("[Country] char(2) NOT NULL", script, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Registrations))]
    public void ConventionModel_HasNoMigrationDifferences_FromTheExplicitIdentityConfiguration(string registration)
    {
        using var explicitContext = new ExplicitVisitContext(Options<ExplicitVisitContext>(o => o.UseSqlServer(SqlServer)));
        using var conventionContext = Create(registration, o => o.UseSqlServer(SqlServer));

        var differ = explicitContext.GetService<IMigrationsModelDiffer>();

        Assert.Empty(differ.GetDifferences(RelationalModel(explicitContext), RelationalModel(conventionContext)));
    }

    [Fact]
    public void Differ_SeesAColumnShapeDifference()
    {
        // Control: the comparison above would notice a convention that got the column wrong (here: unicode).
        using var explicitContext = new ExplicitVisitContext(Options<ExplicitVisitContext>(o => o.UseSqlServer(SqlServer)));
        using var unicodeContext = new UnicodeVisitContext(Options<UnicodeVisitContext>(o => o.UseSqlServer(SqlServer)));

        var differ = explicitContext.GetService<IMigrationsModelDiffer>();

        Assert.NotEmpty(differ.GetDifferences(RelationalModel(explicitContext), RelationalModel(unicodeContext)));
    }

    [Theory]
    [MemberData(nameof(Registrations))]
    public async Task RoundTrip_AndLenientReads(string registration)
    {
        using var database = new SqliteTestDatabase();
        await using (var context = Create(registration, o => database.Configure(o)))
        {
            await context.Database.EnsureCreatedAsync();
            context.Set<Visit>().AddRange(
                new Visit { Id = 1, Ip = new IpAddress("2001:db8::1"), Country = new Country("pl") },
                new Visit { Id = 2, Ip = new IpAddress("10.0.0.1"), Country = new Country("DE") },
                new Visit { Id = 3, Ip = IpAddress.Empty, Country = Country.Empty });
            await context.SaveChangesAsync();

            // Rows written outside the value objects: invalid values, and a char(2) column's padded empty value.
            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO Visits (Id, Ip, Country) VALUES (4, 'not-an-ip', 'ZZ'), (5, '010.0.0.1', '  '), (6, '', '')");
        }

        await using (var context = Create(registration, o => database.Configure(o)))
        {
            var visits = await context.Set<Visit>().AsNoTracking().OrderBy(v => v.Id).ToListAsync();

            Assert.Equal(new IpAddress("2001:db8::1"), visits[0].Ip);
            Assert.Equal("PL", visits[0].Country.Value);
            Assert.Equal("10.0.0.1", visits[1].Ip.Value);
            Assert.Equal(new Country("DE"), visits[1].Country);

            Assert.All(visits.Skip(2), visit =>
            {
                Assert.Equal(IpAddress.Empty, visit.Ip);
                Assert.Equal(Country.Empty, visit.Country);
            });
        }
    }

    private static IRelationalModel RelationalModel(DbContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    private static DbContext Create(string registration, Action<DbContextOptionsBuilder> configure)
        => registration switch
        {
            nameof(ConventionVisitContext) => new ConventionVisitContext(Options<ConventionVisitContext>(configure)),
            nameof(LoopVisitContext) => new LoopVisitContext(Options<LoopVisitContext>(configure)),
            _ => throw new ArgumentOutOfRangeException(nameof(registration)),
        };

    private static DbContextOptions<TContext> Options<TContext>(Action<DbContextOptionsBuilder> configure) where TContext : DbContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        configure(builder);
        return builder.Options;
    }

    // === Model ===

    public class Visit
    {
        public int Id { get; set; }

        public IpAddress Ip { get; set; }

        public Country Country { get; set; }
    }

    /// <summary>Configured by convention only (<c>ConfigureConventions</c>, as DatabaseContextBase does).</summary>
    public class ConventionVisitContext(DbContextOptions<ConventionVisitContext> options) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.UseZonitValueObjectConventions();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Visit>().ToTable("Visits").Property(v => v.Id).ValueGeneratedNever();
    }

    /// <summary>Configured by the property loop only (<c>UseZonitValueObjects</c> in OnModelCreating).</summary>
    public class LoopVisitContext(DbContextOptions<LoopVisitContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Visit>(e =>
            {
                e.ToTable("Visits");
                e.Property(v => v.Id).ValueGeneratedNever();
                e.Property(v => v.Ip);
                e.Property(v => v.Country);
            });

            modelBuilder.UseZonitValueObjects();
        }
    }

    /// <summary>Configured explicitly, exactly as Stand's Identity configures its columns.</summary>
    public class ExplicitVisitContext(DbContextOptions<ExplicitVisitContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Visit>(e =>
            {
                e.ToTable("Visits");
                e.Property(v => v.Id).ValueGeneratedNever();
                e.Property(v => v.Ip).HasConversion(IdentityConverters.IpAddress).HasMaxLength(IpAddress.MaxLength).IsUnicode(false);
                e.Property(v => v.Country).HasConversion(IdentityConverters.Country)
                    .HasMaxLength(Country.MaxLength).IsFixedLength().IsUnicode(false);
            });
    }

    /// <summary>A wrong shape: the IP column as nvarchar.</summary>
    public class UnicodeVisitContext(DbContextOptions<UnicodeVisitContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Visit>(e =>
            {
                e.ToTable("Visits");
                e.Property(v => v.Id).ValueGeneratedNever();
                e.Property(v => v.Ip).HasConversion(IdentityConverters.IpAddress).HasMaxLength(IpAddress.MaxLength);
                e.Property(v => v.Country).HasConversion(IdentityConverters.Country)
                    .HasMaxLength(Country.MaxLength).IsFixedLength().IsUnicode(false);
            });
    }

    /// <summary>The converters of Stand's Identity (LenientConverters).</summary>
    private static class IdentityConverters
    {
        public static readonly ValueConverter<IpAddress, string> IpAddress = new(v => v.Value, s => ReadIp(s));

        public static readonly ValueConverter<Country, string> Country = new(v => v.Value, s => ReadCountry(s));

        private static IpAddress ReadIp(string? value)
            => Zonit.Extensions.IpAddress.TryCreate(value, out var ip) ? ip : Zonit.Extensions.IpAddress.Empty;

        private static Country ReadCountry(string? value)
            => Zonit.Extensions.Country.TryCreate(value, out var country) ? country : Zonit.Extensions.Country.Empty;
    }
}
