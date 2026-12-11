using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Zonit.Extensions.Databases.Tests.Integration;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Every provider's <c>DatabaseContextBase</c> builds the same model: the conventions the integration suite applies
/// through <see cref="ProviderIntegrationTests.IntegrationContext"/>.
/// </summary>
public sealed class ProviderContextBaseTests
{
    [Fact]
    public void SqlServerAndPostgreSqlBases_BuildTheModelOfTheIntegrationSuite()
    {
        var expected = Describe(new SharedContext(Options<SharedContext>(o => o.UseNpgsql("Host=offline.invalid"))));

        Assert.Equal(expected, Describe(new SqlServerContext(Options<SqlServerContext>(o => o.UseSqlServer("Server=offline.invalid")))));
        Assert.Equal(expected, Describe(new PostgreSqlContext(Options<PostgreSqlContext>(o => o.UseNpgsql("Host=offline.invalid")))));
    }

    private static DbContextOptions<T> Options<T>(Action<DbContextOptionsBuilder<T>> configure) where T : DbContext
    {
        var builder = new DbContextOptionsBuilder<T>();
        configure(builder);
        return builder.Options;
    }

    // Provider-neutral facets: what the conventions set, not the store type each provider derives from them.
    private static List<string> Describe(DbContext context)
    {
        using (context)
        {
            var row = context.Model.FindEntityType(typeof(Row))!;
            var lines = row.GetProperties()
                .OrderBy(p => p.Name)
                .Select(p => $"{p.Name}: {p.GetValueConverter()?.GetType().Name} len={p.GetMaxLength()} unicode={p.IsUnicode()} fixed={p.IsFixedLength()} precision={p.GetPrecision()},{p.GetScale()} null={p.IsNullable}")
                .ToList();
            lines.Add($"filters={row.GetDeclaredQueryFilters().Count}");
            lines.Add($"navigations={string.Join(",", row.GetNavigations().Select(n => n.Name))}");
            return lines;
        }
    }

    public sealed class Row : ISoftDeletable
    {
        public int Id { get; set; }
        public IpAddress Ip { get; set; }
        public Country Country { get; set; }
        public Percent Rate { get; set; }
        public Percent? Vat { get; set; }
        public Slug Key { get; set; }
        public UserAgent Agent { get; set; }
        public Title Title { get; set; }
        public Money Amount { get; set; }
        public Url Link { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
        public Guid OwnerId { get; set; }
        public Owner? Owner { get; set; }
    }

    public sealed class Owner
    {
        public Guid Id { get; set; }
    }

    private sealed class SharedContext(DbContextOptions<SharedContext> options) : ProviderIntegrationTests.IntegrationContext(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private sealed class SqlServerContext(DbContextOptions<SqlServerContext> options)
        : Zonit.Extensions.Databases.SqlServer.DatabaseContextBase<SqlServerContext>(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }

    private sealed class PostgreSqlContext(DbContextOptions<PostgreSqlContext> options)
        : Zonit.Extensions.Databases.PostgreSql.DatabaseContextBase<PostgreSqlContext>(options)
    {
        public DbSet<Row> Rows => Set<Row>();
    }
}
