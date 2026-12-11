using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>IgnoreExtensionProperties</c> (on by default in <see cref="DatabaseContextBase{TContext}"/>) ignores an
/// <c>X</c> + <c>XId</c> pair only when the application does not map <c>X</c>'s type itself. Up to 1.1.4 it also
/// ignored real navigations such as <c>Order.Customer</c> + <c>Order.CustomerId</c>.
/// </summary>
public class IgnoreExtensionPropertiesTests
{
    private const string Sqlite = "Data Source=:memory:";

    [Fact]
    public void NavigationToEntityWithDbSet_IsKeptWithItsForeignKey()
    {
        var order = ShopModel<ShopContext>().FindEntityType(typeof(ShopOrder))!;

        var navigation = order.FindNavigation(nameof(ShopOrder.Customer));

        Assert.NotNull(navigation);
        Assert.Equal([nameof(ShopOrder.CustomerId)], navigation.ForeignKey.Properties.Select(p => p.Name));
    }

    [Fact]
    public void NavigationToExplicitlyConfiguredEntity_IsKeptWithItsForeignKey()
    {
        var order = ShopModel<ShopContext>().FindEntityType(typeof(ShopOrder))!;

        var navigation = order.FindNavigation(nameof(ShopOrder.Category));

        Assert.NotNull(navigation);
        Assert.Equal([nameof(ShopOrder.CategoryId)], navigation.ForeignKey.Properties.Select(p => p.Name));
    }

    [Fact]
    public void NavigationToOwnedTypes_IsKept()
    {
        var order = ShopModel<ShopContext>().FindEntityType(typeof(ShopOrder))!;

        // [Owned] on the type, OwnsOne and Owned<T>() before base.OnModelCreating.
        Assert.True(order.FindNavigation(nameof(ShopOrder.ShippingAddress))?.TargetEntityType.IsOwned());
        Assert.True(order.FindNavigation(nameof(ShopOrder.BillingAddress))?.TargetEntityType.IsOwned());
        Assert.True(order.FindNavigation(nameof(ShopOrder.GiftWrap))?.TargetEntityType.IsOwned());
    }

    [Fact]
    public void ExtensionProperties_AreStillIgnored()
    {
        var model = ShopModel<ShopContext>();
        var order = model.FindEntityType(typeof(ShopOrder))!;

        // Types EF Core only found through the property: extension models, whatever their name.
        Assert.Null(order.FindNavigation(nameof(ShopOrder.User)));
        Assert.Null(order.FindNavigation(nameof(ShopOrder.Organization)));
        Assert.Null(model.FindEntityType(typeof(ShopUserModel)));
        Assert.Null(model.FindEntityType(typeof(ShopOrganization)));

        // Their ids stay plain columns.
        Assert.False(order.FindProperty(nameof(ShopOrder.UserId))!.IsForeignKey());
        Assert.False(order.FindProperty(nameof(ShopOrder.OrganizationId))!.IsForeignKey());
    }

    [Fact]
    public void EntityConfiguredAfterBase_NeedsAnExplicitRelationship()
    {
        // Entity<ShopCategory>() after base.OnModelCreating comes too late: the navigation is ignored, as documented.
        var late = ShopModel<LateConfigurationShopContext>().FindEntityType(typeof(ShopOrder))!;
        Assert.Null(late.FindNavigation(nameof(ShopOrder.Category)));

        // HasOne after the base call wins over the ignore.
        var explicitRelationship = ShopModel<ExplicitRelationshipShopContext>().FindEntityType(typeof(ShopOrder))!;
        Assert.NotNull(explicitRelationship.FindNavigation(nameof(ShopOrder.Category)));
    }

    [Fact]
    public async Task NavigationToEntityWithDbSet_CanBeIncluded()
    {
        await using var connection = new SqliteConnection(Sqlite);
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContextFactory<ShopContext>(options => options.UseSqlite(connection));
        var factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<ShopContext>>();

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            db.Add(new ShopOrder { Customer = new ShopCustomer { Name = "customer" } });
            await db.SaveChangesAsync();
        }

        var orders = new SqlServerRepository<ShopOrder, ShopContext>(factory, null!);
        var order = await orders.Include(o => o.Customer).FirstOrDefaultAsync();

        Assert.Equal("customer", order?.Customer?.Name);
    }

    private static IModel ShopModel<TContext>()
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>().UseSqlite(Sqlite).Options;
        using var context = (TContext)Activator.CreateInstance(typeof(TContext), options)!;
        return context.Model;
    }
}

public class ShopOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Entity with a DbSet on the context.
    public Guid CustomerId { get; set; }
    public ShopCustomer? Customer { get; set; }

    // Entity configured explicitly before base.OnModelCreating.
    public Guid? CategoryId { get; set; }
    public ShopCategory? Category { get; set; }

    // Owned through [Owned].
    public Guid? ShippingAddressId { get; set; }
    public ShopShippingAddress? ShippingAddress { get; set; }

    // Owned through OwnsOne before base.OnModelCreating.
    public Guid? BillingAddressId { get; set; }
    public ShopBillingAddress? BillingAddress { get; set; }

    // Owned through modelBuilder.Owned<T>() before base.OnModelCreating.
    public Guid? GiftWrapId { get; set; }
    public ShopGiftWrap? GiftWrap { get; set; }

    // Extension properties: loaded by IDatabaseExtension, not EF Core.
    public Guid? UserId { get; set; }
    public ShopUserModel? User { get; set; }
    public Guid? OrganizationId { get; set; }
    public ShopOrganization? Organization { get; set; }
}

public class ShopCustomer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
}

public class ShopCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
}

[Owned]
public class ShopShippingAddress
{
    public string Street { get; set; } = string.Empty;
}

public class ShopBillingAddress
{
    public string Street { get; set; } = string.Empty;
}

public class ShopGiftWrap
{
    public string Message { get; set; } = string.Empty;
}

public class ShopUserModel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class ShopOrganization
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public class ShopContext(DbContextOptions<ShopContext> options) : DatabaseContextBase<ShopContext>(options)
{
    public DbSet<ShopOrder> Orders => Set<ShopOrder>();
    public DbSet<ShopCustomer> Customers => Set<ShopCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShopCategory>();
        modelBuilder.Entity<ShopOrder>().OwnsOne(o => o.BillingAddress);
        modelBuilder.Owned<ShopGiftWrap>();
        base.OnModelCreating(modelBuilder);
    }
}

public class LateConfigurationShopContext(DbContextOptions<LateConfigurationShopContext> options)
    : DatabaseContextBase<LateConfigurationShopContext>(options)
{
    public DbSet<ShopOrder> Orders => Set<ShopOrder>();
    public DbSet<ShopCustomer> Customers => Set<ShopCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ShopCategory>();
    }
}

public class ExplicitRelationshipShopContext(DbContextOptions<ExplicitRelationshipShopContext> options)
    : DatabaseContextBase<ExplicitRelationshipShopContext>(options)
{
    public DbSet<ShopOrder> Orders => Set<ShopOrder>();
    public DbSet<ShopCustomer> Customers => Set<ShopCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ShopOrder>().HasOne(o => o.Category).WithMany().HasForeignKey(o => o.CategoryId);
    }
}
