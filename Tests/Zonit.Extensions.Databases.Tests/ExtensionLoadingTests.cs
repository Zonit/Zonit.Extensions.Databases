using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// 11.0 (#32): <c>.Extension(...)</c> loads a page with one batched provider call per extension, and a missing
/// provider or a property it cannot load fails loudly instead of leaving the property null.
/// </summary>
public class ExtensionLoadingTests
{
    private static readonly Guid Ann = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();

    [Fact]
    public async Task Extension_LoadsThePageWithOneBatchedCall()
    {
        var provider = new BatchedPersonExtension();
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ => provider));

        var list = await tickets.Extension(t => t.Assignee).OrderBy(t => t.Title).ToListAsync();

        var ids = Assert.Single(provider.Batches);
        Assert.Equal(new[] { Ann, Bob }.Order(), ids.Order());
        Assert.Equal(["Ann", "Bob", "Ann", null, null], list.Select(t => t.Assignee?.Name));
        Assert.Same(list[0].Assignee, list[2].Assignee);
    }

    [Fact]
    public async Task Extension_ProviderWithoutBatching_IsCalledOncePerDistinctId()
    {
        var provider = new SinglePersonExtension();
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ => provider));

        var list = await tickets.Extension(t => t.Assignee).ToListAsync();

        Assert.Equal(2, provider.Calls.Count);
        Assert.Equal(new[] { Ann, Bob }.Order(), provider.Calls.Order());
        Assert.Equal(3, list.Count(t => t.Assignee is not null));
    }

    [Fact]
    public async Task Extension_UsesOneScopePerExtensionPerQuery()
    {
        var created = 0;
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ =>
        {
            Interlocked.Increment(ref created);
            return new SinglePersonExtension();
        }));

        await tickets.Extension(t => t.Assignee).ToListAsync();

        Assert.Equal(1, created);
    }

    [Fact]
    public async Task Extension_SeveralExtensions_ShareOneScopePerRead()
    {
        var created = 0;
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ =>
        {
            Interlocked.Increment(ref created);
            return new SinglePersonExtension();
        }));

        await tickets.Extension(t => t.Assignee).Extension(t => t.Assignee).ToListAsync();

        // Both resolve the scoped provider in the read's one scope.
        Assert.Equal(1, created);
    }

    [Fact]
    public async Task Extension_RegisteredWithAddDatabaseExtension_IsUsed()
    {
        var tickets = Repository(services => services.AddDatabaseExtension<Person, SinglePersonExtension>());

        var ticket = await tickets.Extension(t => t.Assignee).Where(t => t.Title == "a1").FirstOrDefaultAsync();

        Assert.Equal("Ann", ticket!.Assignee?.Name);
    }

    [Fact]
    public async Task AddDatabaseExtension_Twice_TheLastRegistrationWinsEverywhere()
    {
        var services = new ServiceCollection();
        services.AddDatabaseExtension<Person, SinglePersonExtension>();
        services.AddDatabaseExtension<Person, ShoutingPersonExtension>();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var generic = scope.ServiceProvider.GetRequiredService<IDatabaseExtension<Person>>();
        Assert.IsType<ShoutingPersonExtension>(generic);
        Assert.Same(generic, scope.ServiceProvider.GetRequiredKeyedService<IDatabaseExtension>("Extension:" + typeof(Person).FullName));

        var tickets = Repository(services =>
        {
            services.AddDatabaseExtension<Person, SinglePersonExtension>();
            services.AddDatabaseExtension<Person, ShoutingPersonExtension>();
        });
        var ticket = await tickets.Extension(t => t.Assignee).Where(t => t.Title == "a1").FirstOrDefaultAsync();
        Assert.Equal("ANN", ticket!.Assignee?.Name);
    }

    [Fact]
    public async Task Extension_KeepsAValueThatIsAlreadySet()
    {
        var provider = new BatchedPersonExtension();
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ => provider));

        var list = await tickets.Extension(t => t.Assignee).Select(t => new Ticket
        {
            Id = t.Id,
            Title = t.Title,
            AssigneeId = t.AssigneeId,
            Assignee = t.Title == "a1" ? new Person { Name = "preset" } : null,
        }).OrderBy(t => t.Title).ToListAsync();

        Assert.Equal("preset", list[0].Assignee?.Name);
        Assert.Equal("Ann", list[2].Assignee?.Name);
    }

    [Fact]
    public async Task Extension_NoProviderRegistered_Throws()
    {
        var tickets = Repository(_ => { });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tickets.Extension(t => t.Assignee).ToListAsync());

        Assert.Contains("IDatabaseExtension<Person>", error.Message);
        Assert.Contains("AddDatabaseExtension<Person, TImplementation>()", error.Message);
    }

    [Fact]
    public async Task Extension_NoProviderRegistered_ThrowsAlsoWithoutRows()
    {
        var tickets = Repository(_ => { });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => tickets.Extension(t => t.Assignee).Where(t => t.Title == "missing").ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => tickets.Extension(t => t.Assignee).Where(t => t.Title == "missing").FirstOrDefaultAsync());
    }

    [Fact]
    public async Task Extension_PropertyWithoutAGuidId_Throws()
    {
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ => new SinglePersonExtension()));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => tickets.Extension(t => t.Reviewer).ToListAsync());

        Assert.Contains("ReviewerId", error.Message);
    }

    [Fact]
    public async Task Extension_ExpressionThatIsNotAPropertyOfTheEntity_Throws()
    {
        var tickets = Repository(services => services.AddScoped<IDatabaseExtension<Person>>(_ => new SinglePersonExtension()));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => tickets.Extension(t => t.Assignee!.Name).ToListAsync());

        Assert.Contains("must select a property of the entity", error.Message);
    }

    private static SqlServerRepository<Ticket, TicketContext> Repository(Action<IServiceCollection> configure)
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContextFactory<TicketContext>(o => o.UseInMemoryDatabase(databaseName));
        configure(services);
        var provider = services.BuildServiceProvider();

        var factory = provider.GetRequiredService<IDbContextFactory<TicketContext>>();
        using (var db = factory.CreateDbContext())
        {
            db.Tickets.AddRange(
                new Ticket { Title = "a1", AssigneeId = Ann },
                new Ticket { Title = "b1", AssigneeId = Bob },
                new Ticket { Title = "c1", AssigneeId = Ann },
                new Ticket { Title = "d1", AssigneeId = null },
                new Ticket { Title = "e1", AssigneeId = Guid.Empty });
            db.SaveChanges();
        }

        return new SqlServerRepository<Ticket, TicketContext>(factory, provider);
    }

    public class TicketContext(DbContextOptions<TicketContext> options) : DbContext(options)
    {
        public DbSet<Ticket> Tickets => Set<Ticket>();
    }

    public class Ticket
    {
        public int Id { get; set; }
        public string Title { get; set; } = "";
        public Guid? AssigneeId { get; set; }

        [NotMapped]
        public Person? Assignee { get; set; }

        /// <summary>No <c>ReviewerId</c>: an extension cannot load it.</summary>
        [NotMapped]
        public Person? Reviewer { get; set; }
    }

    public class Person
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    private static Person? Find(Guid id)
        => id == Ann ? new Person { Id = Ann, Name = "Ann" } : id == Bob ? new Person { Id = Bob, Name = "Bob" } : null;

    /// <summary>Implements only the single-id method, like the 1.1.x providers.</summary>
    public sealed class SinglePersonExtension : IDatabaseExtension<Person>
    {
        public List<Guid> Calls { get; } = [];

        public Task<Person?> InitializeAsync(Guid id, CancellationToken cancellationToken = default)
        {
            Calls.Add(id);
            return Task.FromResult(Find(id));
        }
    }

    /// <summary>Upper-cases the names.</summary>
    public sealed class ShoutingPersonExtension : IDatabaseExtension<Person>
    {
        public Task<Person?> InitializeAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Find(id) is { } person ? new Person { Id = person.Id, Name = person.Name.ToUpperInvariant() } : null);
    }

    /// <summary>Loads a page in one call.</summary>
    public sealed class BatchedPersonExtension : IDatabaseExtension<Person>
    {
        public List<IReadOnlyCollection<Guid>> Batches { get; } = [];

        public Task<Person?> InitializeAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The query must use InitializeManyAsync.");

        public Task<IReadOnlyDictionary<Guid, Person>> InitializeManyAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken = default)
        {
            Batches.Add(ids);
            IReadOnlyDictionary<Guid, Person> found = ids
                .Select(Find)
                .OfType<Person>()
                .ToDictionary(p => p.Id);
            return Task.FromResult(found);
        }
    }
}
