using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Microsoft.Data.SqlClient;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Testing;
using Zonit.Extensions.Databases.Tests.Integration;

namespace Zonit.Extensions.Databases.Tests.Testing;

/// <summary>
/// #5: <see cref="TestDatabase{TContext}"/> runs an app's own context, registration and repositories on SQLite in
/// memory, or on a real server in a database it creates and drops.
/// </summary>
public class TestDatabaseTests
{
    [Fact]
    public async Task InMemory_RunsTheAppsRegistrationAndRepositories()
    {
        await using var database = await TestDatabase<ShopContext>.CreateAsync(AppServices);

        var products = database.GetRequiredService<IProductRepository>();
        await products.AddAsync(new Product { Name = new Title("Kettle"), Price = 30m });
        var hidden = await products.AddAsync(new Product { Name = new Title("Toaster"), Price = 20m });
        await products.SoftDeleteAsync(hidden);

        Assert.True(database.IsInMemory);
        var visible = Assert.Single(await products.OrderBy(p => p.Id).ToListAsync());
        Assert.Equal("Kettle", visible.Name.Value);
        Assert.Equal(2, await products.Where(p => p.Id > 0).WithDeleted().CountAsync());
        Assert.Equal(1, (await products.OrderBy(p => p.Id).ToPageAsync(1, 10)).TotalCount);
    }

    [Fact]
    public async Task InMemory_EachDatabaseStartsEmpty_AndIsRemovedOnDispose()
    {
        var first = await TestDatabase<ShopContext>.CreateAsync(AppServices);
        await using var second = await TestDatabase<ShopContext>.CreateAsync(AppServices);

        await first.GetRequiredService<IProductRepository>().AddAsync(new Product { Name = new Title("Kettle") });

        Assert.Equal(0, await second.GetRequiredService<IProductRepository>().CountAsync());

        var connectionString = first.ConnectionString;
        await first.DisposeAsync();
        await first.DisposeAsync();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'";
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task InMemory_ParallelOperations_Work()
    {
        await using var database = await TestDatabase<ShopContext>.CreateAsync(AppServices);
        var products = database.GetRequiredService<IProductRepository>();

        await Task.WhenAll(Enumerable.Range(1, 20).Select(i => products.AddAsync(new Product { Name = new Title($"P{i}") })));
        var counts = await Task.WhenAll(Enumerable.Range(1, 10).Select(_ => products.CountAsync()));

        Assert.All(counts, count => Assert.Equal(20, count));
    }

    [Fact]
    public async Task ContextNotRegistered_IsRegistered_AndCreateContextSeesTheSameData()
    {
        await using var database = await TestDatabase<ShopContext>.CreateAsync(services => { });

        await using (var context = await database.CreateContextAsync())
        {
            context.Products.Add(new Product { Name = new Title("Seeded") });
            await context.SaveChangesAsync();
        }

        var factory = database.GetRequiredService<IDbContextFactory<ShopContext>>();
        var repository = new ProductRepository(new RepositoryContext<ShopContext>(factory, database.Services));
        Assert.Equal("Seeded", (await repository.FirstOrDefaultAsync())!.Name.Value);
    }

    [Fact]
    public async Task ConfigureContext_AppliesOnTheTestDatabase()
    {
        var commands = new List<string>();

        await using var database = await TestDatabase<ShopContext>.CreateAsync(
            AppServices,
            options => options.ConfigureContext(builder => builder.LogTo(commands.Add, [DbLoggerCategory.Database.Command.Name])));
        await database.GetRequiredService<IProductRepository>().CountAsync();

        Assert.Contains(commands, line => line.Contains("COUNT(*)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UseServer_WithoutAConnectionString_StaysInMemory()
    {
        await using var database = await TestDatabase<ShopContext>.CreateAsync(
            AppServices,
            options => options.UseServer(null, (builder, connectionString) => builder.UseSqlServer(connectionString)));

        Assert.True(database.IsInMemory);
    }

    [Theory, SqlServerData, PostgreSqlData]
    public async Task UseServer_CreatesItsOwnDatabase_AndDropsIt(string providerName)
    {
        var server = Environment.GetEnvironmentVariable(IntegrationProvider.Get(providerName).Variable)!;
        var isSqlServer = providerName == nameof(IntegrationProvider.SqlServer);

        // The server string may name a database: the helper must not use it.
        var named = isSqlServer ? server + ";Database=master" : server + ";Database=postgres";

        var database = await TestDatabase<ShopContext>.CreateAsync(
            AppServices,
            options => options.UseServer(named, (builder, connectionString) =>
            {
                if (isSqlServer)
                    builder.UseSqlServer(connectionString);
                else
                    builder.UseNpgsql(connectionString);
            }));

        string name;
        await using (database)
        {
            Assert.False(database.IsInMemory);
            name = DatabaseName(database.ConnectionString);
            Assert.StartsWith("zonit_test_", name, StringComparison.Ordinal);
            Assert.True(await DatabaseExistsAsync(isSqlServer, server, name));

            var products = database.GetRequiredService<IProductRepository>();
            await products.AddAsync(new Product { Name = new Title("Kettle"), Price = 30m });
            Assert.Equal(30m, (await products.FirstOrDefaultAsync())!.Price);
        }

        Assert.False(await DatabaseExistsAsync(isSqlServer, server, name));
    }

    // === Helpers ===

    /// <summary>What an app registers: its context the usual way, and its repositories.</summary>
    private static void AppServices(IServiceCollection services)
    {
        services.AddDbSqlServer<ShopContext>();
        services.AddScoped<IProductRepository, ProductRepository>();
    }

    private static string DatabaseName(string connectionString)
        => (string)new System.Data.Common.DbConnectionStringBuilder { ConnectionString = connectionString }["Database"];

    private static async Task<bool> DatabaseExistsAsync(bool isSqlServer, string server, string name)
    {
        if (isSqlServer)
        {
            await using var connection = new SqlConnection(server);
            await connection.OpenAsync();
            await using var command = new SqlCommand("SELECT DB_ID(@name)", connection);
            command.Parameters.AddWithValue("@name", name);
            return await command.ExecuteScalarAsync() is not (null or DBNull);
        }

        await using var postgres = new NpgsqlConnection(server);
        await postgres.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT COUNT(*) FROM pg_database WHERE datname = @name", postgres);
        query.Parameters.AddWithValue("name", name);
        return (long)(await query.ExecuteScalarAsync())! > 0;
    }

    public interface IProductRepository : IDatabaseRepository<Product>;

    public sealed class ProductRepository(RepositoryContext<ShopContext> context)
        : SqlServerRepository<Product, ShopContext>(context), IProductRepository;

    public sealed class ShopContext(DbContextOptions<ShopContext> options) : DatabaseContextBase<ShopContext>(options)
    {
        public DbSet<Product> Products => Set<Product>();
    }

    public sealed class Product : ISoftDeletable
    {
        public int Id { get; set; }
        public Title Name { get; set; }
        public decimal Price { get; set; }
        public DateTimeOffset? DeletedAt { get; set; }
    }
}
