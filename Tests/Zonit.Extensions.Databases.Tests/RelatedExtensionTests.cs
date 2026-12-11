using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// #7: <c>.Extension(navigation, property)</c> loads extension properties of included related entities, single and
/// collection navigations at any depth, with one batched provider call per extension.
/// </summary>
public class RelatedExtensionTests
{
    private static readonly Guid Ann = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Cid = Guid.NewGuid();

    [Fact]
    public async Task Collection_LoadsEveryElement_InOneBatch()
    {
        var (boards, _, people) = Repositories();

        var rows = await boards.Include(b => b.Teams).Extension(b => b.Teams, t => t.Manager).OrderBy(b => b.Name).ToListAsync();

        // alpha: blue (Bob), red (Ann); beta: green (no manager), red (Ann).
        Assert.Equal([["Bob", "Ann"], [null, "Ann"]], rows.Select(b => b.Teams.OrderBy(t => t.Name).Select(t => t.Manager?.Name).ToArray()));
        var batch = Assert.Single(people.Batches);
        Assert.Equal(new[] { Ann, Bob }.Order(), batch.Order());
    }

    [Fact]
    public async Task SingleNavigation_AndAPathThroughIt()
    {
        var (_, members, people) = Repositories();

        var rows = await members
            .Include(m => m.Team).ThenInclude(t => t!.Board)
            .Extension(m => m.Team, t => t.Manager)
            .Extension(m => m.Team!.Board, b => b.Owner)
            .OrderBy(m => m.Id)
            .ToListAsync();

        Assert.Equal(["Ann", "Ann", "Bob", "Ann", null], rows.Select(m => m.Team!.Manager?.Name));
        Assert.All(rows, m => Assert.Equal("Cid", m.Team!.Board!.Owner!.Name));
        Assert.Equal(2, people.Batches.Count);
    }

    [Fact]
    public async Task CollectionsOfCollections_SelectMany_InOneBatch()
    {
        var (boards, _, people) = Repositories();

        var rows = await boards
            .Include(b => b.Teams).ThenInclude(t => t.Members)
            .Extension(b => b.Teams.SelectMany(t => t.Members), m => m.Person)
            .ToListAsync();

        var members = rows.SelectMany(b => b.Teams).SelectMany(t => t.Members).ToList();
        Assert.Equal(5, members.Count);
        Assert.Equal(4, members.Count(m => m.Person is not null));
        Assert.All(members.Where(m => m.Person is null), m => Assert.Null(m.PersonId));
        Assert.Equal(new[] { Ann, Bob, Cid }.Order(), Assert.Single(people.Batches).Order());
    }

    [Fact]
    public async Task RootAndRelated_OneBatchPerExtension_AndAPage()
    {
        var (boards, _, people) = Repositories();

        var page = await boards
            .Include(b => b.Teams)
            .Extension(b => b.Owner)
            .Extension(b => b.Teams, t => t.Manager)
            .OrderBy(b => b.Name)
            .ToPageAsync(1, 1);

        var board = Assert.Single(page.Items);
        Assert.Equal("Cid", board.Owner!.Name);
        Assert.All(board.Teams, t => Assert.NotNull(t.Manager));
        Assert.Equal(2, people.Batches.Count);
    }

    [Fact]
    public async Task FilteredInclude_CountsAsIncluded()
    {
        var (boards, _, _) = Repositories();

        var rows = await boards
            .Include(b => b.Teams.Where(t => t.Name != "red"))
            .Extension(b => b.Teams, t => t.Manager)
            .Where(b => b.Name == "alpha")
            .ToListAsync();

        Assert.Equal("Bob", Assert.Single(Assert.Single(rows).Teams).Manager!.Name);
    }

    [Fact]
    public async Task OwnedNavigation_NeedsNoInclude()
    {
        var (boards, _, _) = Repositories();

        var rows = await boards.Extension(b => b.Settings, s => s.Reviewer).Where(b => b.Name == "alpha").ToListAsync();

        Assert.Equal("Bob", Assert.Single(rows).Settings.Reviewer!.Name);
    }

    [Fact]
    public async Task NavigationNotIncluded_Throws_AlsoWithoutRows()
    {
        var (boards, members, people) = Repositories();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => boards.Extension(b => b.Teams, t => t.Manager).ToListAsync());
        Assert.Contains("Teams", error.Message, StringComparison.Ordinal);
        Assert.Contains(".Include(x => x.Teams)", error.Message, StringComparison.Ordinal);

        var nested = await Assert.ThrowsAsync<InvalidOperationException>(
            () => members.Include(m => m.Team).Extension(m => m.Team!.Board, b => b.Owner).Where(m => m.Id < 0).ToListAsync());
        Assert.Contains(".Include(x => x.Team).ThenInclude(y => y.Board)", nested.Message, StringComparison.Ordinal);

        Assert.Empty(people.Batches);
    }

    [Fact]
    public async Task NotAPathOfProperties_Throws()
    {
        var (boards, _, _) = Repositories();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => boards.Include(b => b.Teams).Extension(b => b.Teams.Where(t => t.Name != ""), t => t.Manager).ToListAsync());

        Assert.Contains("path of properties", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AlreadySet_AndMissingIds_AreLeftAlone()
    {
        var (_, members, people) = Repositories();

        var rows = await members.Include(m => m.Team).Extension(m => m.Team, t => t.Manager).Where(m => m.Team!.Name == "green").ToListAsync();

        Assert.All(rows, m => Assert.Null(m.Team!.Manager));
        Assert.Empty(people.Batches);
    }

    // === Helpers ===

    private static (IDatabaseRepository<Board> Boards, IDatabaseRepository<Member> Members, BatchedPeople People) Repositories()
    {
        var databaseName = Guid.NewGuid().ToString();
        var people = new BatchedPeople();
        var services = new ServiceCollection();
        services.AddDbContextFactory<BoardContext>(o => o.UseInMemoryDatabase(databaseName));
        services.AddSingleton<IDatabaseExtension<Person>>(people);
        var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<BoardContext>>();

        using (var db = factory.CreateDbContext())
        {
            // alpha: red (Ann) with two members, blue (Bob) with one; beta: red (Ann) with one, green (no manager).
            db.Boards.AddRange(
                new Board
                {
                    Name = "alpha",
                    OwnerId = Cid,
                    Settings = new BoardSettings { ReviewerId = Bob },
                    Teams =
                    [
                        new Team { Name = "red", ManagerId = Ann, Members = [new Member { PersonId = Ann }, new Member { PersonId = Bob }] },
                        new Team { Name = "blue", ManagerId = Bob, Members = [new Member { PersonId = Cid }] },
                    ],
                },
                new Board
                {
                    Name = "beta",
                    OwnerId = Cid,
                    Settings = new BoardSettings(),
                    Teams =
                    [
                        new Team { Name = "red", ManagerId = Ann, Members = [new Member { PersonId = Ann }] },
                        new Team { Name = "green", ManagerId = null },
                    ],
                });
            db.SaveChanges();
        }

        // The green team has no members; give it one so a single-navigation read sees it.
        using (var db = factory.CreateDbContext())
        {
            db.Add(new Member { TeamId = db.Set<Team>().Single(t => t.Name == "green").Id, PersonId = null });
            db.SaveChanges();
        }

        return (
            new SqlServerRepository<Board, BoardContext>(factory, provider),
            new SqlServerRepository<Member, BoardContext>(factory, provider),
            people);
    }

    public class BoardContext(DbContextOptions<BoardContext> options) : DbContext(options)
    {
        public DbSet<Board> Boards => Set<Board>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Board>().OwnsOne(b => b.Settings);
            modelBuilder.Entity<Board>().HasMany(b => b.Teams).WithOne(t => t.Board).HasForeignKey(t => t.BoardId);
            modelBuilder.Entity<Team>().HasMany(t => t.Members).WithOne(m => m.Team).HasForeignKey(m => m.TeamId);
        }
    }

    public class Board
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public Guid? OwnerId { get; set; }

        [NotMapped]
        public Person? Owner { get; set; }

        public BoardSettings Settings { get; set; } = new();
        public List<Team> Teams { get; set; } = [];
    }

    public class BoardSettings
    {
        public Guid? ReviewerId { get; set; }

        [NotMapped]
        public Person? Reviewer { get; set; }
    }

    public class Team
    {
        public int Id { get; set; }
        public int BoardId { get; set; }
        public Board? Board { get; set; }
        public string Name { get; set; } = "";
        public Guid? ManagerId { get; set; }

        [NotMapped]
        public Person? Manager { get; set; }

        public List<Member> Members { get; set; } = [];
    }

    public class Member
    {
        public int Id { get; set; }
        public int TeamId { get; set; }
        public Team? Team { get; set; }
        public Guid? PersonId { get; set; }

        [NotMapped]
        public Person? Person { get; set; }
    }

    public class Person
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class BatchedPeople : IDatabaseExtension<Person>
    {
        private static readonly Dictionary<Guid, string> Names = new() { [Ann] = "Ann", [Bob] = "Bob", [Cid] = "Cid" };

        public List<IReadOnlyCollection<Guid>> Batches { get; } = [];

        public Task<Person?> InitializeAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The query must use InitializeManyAsync.");

        public Task<IReadOnlyDictionary<Guid, Person>> InitializeManyAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken = default)
        {
            Batches.Add(ids);
            IReadOnlyDictionary<Guid, Person> found = ids.ToDictionary(id => id, id => new Person { Id = id, Name = Names[id] });
            return Task.FromResult(found);
        }
    }
}
