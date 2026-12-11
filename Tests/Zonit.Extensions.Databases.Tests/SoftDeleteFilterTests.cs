using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.SqlServer.Extensions;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// The <see cref="SoftDeleteQueryFilter.Name"/> query filter: hidden by default, <c>WithDeleted()</c>/<c>OnlyDeleted()</c>,
/// the repository methods that bypass it, and how it coexists with the context's own filters.
/// </summary>
/// <remarks>
/// Runs on SQLite: <c>DeleteRangeAsync</c> needs <c>ExecuteDelete</c>, which InMemory does not support.
/// </remarks>
public sealed class SoftDeleteFilterTests : IDisposable
{
    #region Model

    public class Note : ISoftDeletable
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; } = string.Empty;
        public DateTimeOffset? DeletedAt { get; set; }
        public Guid? FolderId { get; set; }
    }

    public class Folder
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public List<Note> Notes { get; set; } = [];
    }

    public class Counter : ISoftDeletable
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTimeOffset? DeletedAt { get; set; }
    }

    /// <summary>
    /// Has an unnamed filter of the context's own.
    /// </summary>
    public class LegacyNote : ISoftDeletable
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; } = string.Empty;
        public DateTimeOffset? DeletedAt { get; set; }
    }

    /// <summary>
    /// Has a named "Tenant" filter of the context's own.
    /// </summary>
    public class TenantNote : ISoftDeletable
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Tenant { get; set; } = string.Empty;
        public DateTimeOffset? DeletedAt { get; set; }
    }

    /// <summary>
    /// The context replaces the soft-delete filter with its own under the same name.
    /// </summary>
    public class ReplacedFilterNote : ISoftDeletable
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTimeOffset? DeletedAt { get; set; }
    }

    public class SoftDeleteContext(DbContextOptions<SoftDeleteContext> options)
        : DatabaseContextBase<SoftDeleteContext>(options)
    {
        public DbSet<Note> Notes => Set<Note>();
        public DbSet<Folder> Folders => Set<Folder>();
        public DbSet<Counter> Counters => Set<Counter>();
        public DbSet<LegacyNote> LegacyNotes => Set<LegacyNote>();
        public DbSet<TenantNote> TenantNotes => Set<TenantNote>();
        public DbSet<ReplacedFilterNote> ReplacedFilterNotes => Set<ReplacedFilterNote>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<LegacyNote>().HasQueryFilter(n => n.Text != "hidden");
            modelBuilder.Entity<TenantNote>().HasQueryFilter("Tenant", n => n.Tenant == "a");
            modelBuilder.Entity<ReplacedFilterNote>().HasQueryFilter(SoftDeleteQueryFilter.Name, n => true);

            base.OnModelCreating(modelBuilder);
        }
    }

    public class OptedOutContext(DbContextOptions<OptedOutContext> options)
        : DatabaseContextBase<OptedOutContext>(options)
    {
        public DbSet<Note> Notes => Set<Note>();

        protected override bool EnableSoftDeleteFilter => false;
    }

    public class PlainContext(DbContextOptions<PlainContext> options) : DbContext(options)
    {
        public DbSet<Note> Notes => Set<Note>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.UseZonitSoftDeleteFilter();
    }

    #endregion

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly CommandLog _commands = new();

    public SoftDeleteFilterTests() => _connection.Open();

    public void Dispose() => _connection.Dispose();

    private IDbContextFactory<TContext> CreateFactory<TContext>() where TContext : DbContext
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<TContext>(options => options.UseSqlite(_connection).AddInterceptors(_commands));

        var factory = services.BuildServiceProvider().GetRequiredService<IDbContextFactory<TContext>>();

        using var db = factory.CreateDbContext();
        db.Database.EnsureCreated();

        return factory;
    }

    private static SqlServerRepository<TEntity, TContext> Repository<TEntity, TContext>(IDbContextFactory<TContext> factory)
        where TEntity : class
        where TContext : DbContext
        => new(factory, null!);

    /// <summary>
    /// Adds an alive note ("alive") and a soft-deleted note ("deleted") in one folder.
    /// </summary>
    private static async Task<(Note Alive, Note Deleted, Folder Folder)> SeedNotesAsync<TContext>(IDbContextFactory<TContext> factory)
        where TContext : DbContext
    {
        var alive = new Note { Text = "alive" };
        var deleted = new Note { Text = "deleted", DeletedAt = DateTimeOffset.UtcNow.AddDays(-1) };
        var folder = new Folder { Name = "folder", Notes = [alive, deleted] };

        await using var db = await factory.CreateDbContextAsync();
        if (db.Model.FindEntityType(typeof(Folder)) is not null)
            db.Add(folder);
        else
            db.AddRange(alive, deleted);

        await db.SaveChangesAsync();
        return (alive, deleted, folder);
    }

    private static async Task<List<TEntity>> AllRowsAsync<TEntity>(IDbContextFactory<SoftDeleteContext> factory)
        where TEntity : class
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().ToListAsync();
    }

    #region Reads

    [Fact]
    public async Task Reads_HideSoftDeletedRows()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        var list = await repository.ToListAsync();

        Assert.Equal(alive.Id, Assert.Single(list).Id);
        Assert.Equal(1, await repository.CountAsync());
        Assert.False(await repository.Where(n => n.Id == deleted.Id).AnyAsync());
        Assert.Null(await repository.GetByIdAsync(deleted.Id));
        Assert.NotNull(await repository.GetByIdAsync(alive.Id));
    }

    [Fact]
    public async Task WithDeleted_ReturnsAllRows()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(2, await repository.AsQuery().WithDeleted().CountAsync());
        Assert.Equal(2, (await repository.AsQuery().WithDeleted().ToListAsync()).Count);
    }

    [Fact]
    public async Task OnlyDeleted_ReturnsSoftDeletedRows()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        var list = await repository.AsQuery().OnlyDeleted().ToListAsync();

        Assert.Equal(deleted.Id, Assert.Single(list).Id);
    }

    [Fact]
    public async Task OnlyDeleted_OnEntityWithoutSoftDelete_Throws()
    {
        var repository = Repository<Folder, SoftDeleteContext>(CreateFactory<SoftDeleteContext>());

        Assert.Throws<InvalidOperationException>(() => repository.AsQuery().OnlyDeleted());
        // WithDeleted has nothing to bypass, which is fine.
        Assert.Equal(0, await repository.AsQuery().WithDeleted().CountAsync());
    }

    [Fact]
    public async Task Include_HidesSoftDeletedChildren_UnlessWithDeleted()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Folder, SoftDeleteContext>(factory);

        var folder = await repository.AsQuery().Include(f => f.Notes).FirstOrDefaultAsync();
        var folderWithDeleted = await repository.AsQuery().Include(f => f.Notes).WithDeleted().FirstOrDefaultAsync();

        Assert.Equal("alive", Assert.Single(folder!.Notes).Text);
        Assert.Equal(2, folderWithDeleted!.Notes.Count);
    }

    [Fact]
    public async Task WithDeleted_DoesNotChangeTheQueryItWasCalledOn()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var query = Repository<Note, SoftDeleteContext>(factory).AsQuery();

        _ = query.WithDeleted();

        Assert.Equal(1, await query.CountAsync());
    }

    #endregion

    #region Repository methods that bypass the filter

    [Fact]
    public async Task RestoreAsync_FindsTheSoftDeletedRow()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.True(await repository.RestoreAsync(deleted.Id));

        Assert.NotNull(await repository.GetByIdAsync(deleted.Id));
        Assert.Equal(2, await repository.CountAsync());
    }

    [Fact]
    public async Task RestoreAsync_IntKey()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var repository = Repository<Counter, SoftDeleteContext>(factory);
        var counter = await repository.AddAsync(new Counter { Name = "c" });
        Assert.True(await repository.SoftDeleteAsync(counter.Id));
        Assert.Null(await repository.GetByIdAsync(counter.Id));

        Assert.True(await repository.RestoreAsync(counter.Id));

        Assert.NotNull(await repository.GetByIdAsync(counter.Id));
    }

    [Fact]
    public async Task SoftDeleteAsync_IntKey_MarksTheRow_ASecondCallReturnsFalse()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var repository = Repository<Counter, SoftDeleteContext>(factory);
        var counter = await repository.AddAsync(new Counter { Name = "c" });

        Assert.True(await repository.SoftDeleteAsync(counter.Id));
        var deletedAt = Assert.Single(await AllRowsAsync<Counter>(factory)).DeletedAt;

        Assert.False(await repository.SoftDeleteAsync(counter.Id));
        Assert.False(await repository.SoftDeleteAsync(counter.Id + 1));

        Assert.NotNull(deletedAt);
        Assert.Equal(deletedAt, Assert.Single(await AllRowsAsync<Counter>(factory)).DeletedAt);
        Assert.Empty(await repository.ToListAsync());
    }

    [Fact]
    public async Task RestoreAsync_KeepsTheContextsOtherFilters()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var otherTenant = new TenantNote { Tenant = "b", DeletedAt = DateTimeOffset.UtcNow };
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.Add(otherTenant);
            await db.SaveChangesAsync();
        }

        var repository = Repository<TenantNote, SoftDeleteContext>(factory);

        Assert.False(await repository.RestoreAsync(otherTenant.Id));
        Assert.NotNull(Assert.Single(await AllRowsAsync<TenantNote>(factory)).DeletedAt);
    }

    [Fact]
    public async Task RestoreAsync_SendsTheKeyAsAParameter()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        _commands.Clear();

        await Repository<Note, SoftDeleteContext>(factory).RestoreAsync(deleted.Id);

        var select = Assert.Single(_commands.Texts, t => t.TrimStart().StartsWith("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain(deleted.Id.ToString(), select, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("@", select);
    }

    [Fact]
    public async Task DeleteAsync_RemovesASoftDeletableRow()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, _, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.True(await repository.DeleteAsync(alive));

        Assert.DoesNotContain(await AllRowsAsync<Note>(factory), n => n.Id == alive.Id);
    }

    [Fact]
    public async Task DeleteAsync_Hard_RemovesASoftDeletedRow()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.True(await repository.DeleteAsync(deleted.Id));

        Assert.DoesNotContain(await AllRowsAsync<Note>(factory), n => n.Id == deleted.Id);
    }

    [Fact]
    public async Task SoftDeleteAsync_AlreadySoftDeleted_ReturnsFalseAndKeepsDeletedAt()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.False(await repository.SoftDeleteAsync(deleted.Id));

        var row = Assert.Single(await AllRowsAsync<Note>(factory), n => n.Id == deleted.Id);
        Assert.Equal(deleted.DeletedAt, row.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteAsync_EntityAlreadySoftDeleted_ReturnsFalseAndKeepsDeletedAt()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);
        var first = deleted.DeletedAt;

        Assert.False(await repository.SoftDeleteAsync(deleted));

        Assert.Equal(first, deleted.DeletedAt);
        var row = Assert.Single(await AllRowsAsync<Note>(factory), n => n.Id == deleted.Id);
        Assert.Equal(first, row.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteAsync_StaleEntityOfASoftDeletedRow_ReturnsFalseAndKeepsDeletedAt()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        // Read before the row was soft-deleted.
        var stale = new Note { Id = deleted.Id, Text = deleted.Text, FolderId = deleted.FolderId, DeletedAt = null };

        Assert.False(await repository.SoftDeleteAsync(stale));

        Assert.Null(stale.DeletedAt);
        var row = Assert.Single(await AllRowsAsync<Note>(factory), n => n.Id == deleted.Id);
        Assert.Equal(deleted.DeletedAt, row.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteAsync_EntityOfAMissingRow_ReturnsFalse()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.False(await repository.SoftDeleteAsync(new Note { Text = "never saved" }));

        Assert.Equal(2, (await AllRowsAsync<Note>(factory)).Count);
    }

    [Fact]
    public async Task SoftDeleteAsync_Entity_MarksALiveRow()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, _, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.True(await repository.SoftDeleteAsync(alive));

        Assert.NotNull(alive.DeletedAt);
        var row = Assert.Single(await AllRowsAsync<Note>(factory), n => n.Id == alive.Id);
        Assert.Equal(alive.DeletedAt, row.DeletedAt);
    }

    [Fact]
    public async Task UpsertAsync_OverwritesASoftDeletedRow()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (_, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        await repository.UpsertAsync(new Note { Id = deleted.Id, Text = "replaced", FolderId = deleted.FolderId });

        var note = await repository.GetByIdAsync(deleted.Id);
        Assert.Equal("replaced", note!.Text);
        Assert.Null(note.DeletedAt);
    }

    [Fact]
    public async Task DeleteRangeAsync_DeletesSoftDeletedRowsToo()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(2, await repository.Where(n => n.Text != "").DeleteRangeAsync());
        Assert.Empty(await AllRowsAsync<Note>(factory));
    }

    [Fact]
    public async Task OnlyDeleted_DeleteRangeAsync_PurgesSoftDeletedRows()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, _, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(1, await repository.AsQuery().OnlyDeleted().DeleteRangeAsync());
        Assert.Equal(alive.Id, Assert.Single(await AllRowsAsync<Note>(factory)).Id);
    }

    /// <summary>
    /// A hard delete bypasses the soft-delete filter, so its page is a page of every row; a soft delete selects as a read
    /// does, so its page is a page of the rows not deleted yet. "deleted" sorts after "alive".
    /// </summary>
    [Fact]
    public async Task DeleteRangeAsync_Paged_PagesOverEveryRow_SoftDeletedOnesIncluded()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, _, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(1, await repository.OrderByDescending(n => n.Text).Take(1).DeleteRangeAsync(CancellationToken.None));

        var row = Assert.Single(await AllRowsAsync<Note>(factory));
        Assert.Equal(alive.Id, row.Id);
        Assert.Null(row.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_Paged_PagesOverTheRowsNotDeletedYet()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(1, await repository.OrderByDescending(n => n.Text).Take(1).SoftDeleteRangeAsync(CancellationToken.None));

        var rows = await AllRowsAsync<Note>(factory);
        Assert.Equal(2, rows.Count);
        Assert.NotNull(Assert.Single(rows, n => n.Id == alive.Id).DeletedAt);
        Assert.Equal(deleted.DeletedAt, Assert.Single(rows, n => n.Id == deleted.Id).DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_MarksTheSelectedPage_ReadsHideIt()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var repository = Repository<Note, SoftDeleteContext>(factory);
        foreach (var text in new[] { "n1", "n2", "n3", "n4" })
            await repository.AddAsync(new Note { Text = text });

        var before = DateTimeOffset.UtcNow;
        Assert.Equal(2, await repository.OrderBy(n => n.Text).Skip(1).Take(2).SoftDeleteRangeAsync());

        Assert.Equal(["n1", "n4"], (await repository.OrderBy(n => n.Text).ToListAsync()).Select(n => n.Text));
        var rows = (await AllRowsAsync<Note>(factory)).OrderBy(n => n.Text).ToList();
        Assert.Equal(4, rows.Count);
        Assert.All(rows.Where(n => n.Text is "n2" or "n3"), n => Assert.True(n.DeletedAt >= before));
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_AlreadyDeletedRowsKeepTheirDeletedAt()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        var (alive, deleted, _) = await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(1, await repository.AsQuery().WithDeleted().SoftDeleteRangeAsync());
        Assert.Equal(0, await repository.AsQuery().OnlyDeleted().SoftDeleteRangeAsync());

        var rows = await AllRowsAsync<Note>(factory);
        Assert.Equal(2, rows.Count);
        Assert.NotNull(Assert.Single(rows, n => n.Id == alive.Id).DeletedAt);
        Assert.Equal(deleted.DeletedAt, Assert.Single(rows, n => n.Id == deleted.Id).DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_NothingSelected_WritesNothing()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        _commands.Clear();

        var repository = Repository<Note, SoftDeleteContext>(factory);

        // No row matches; and the only rows selected are deleted already.
        Assert.Equal(0, await repository.Where(n => n.Text == "none").SoftDeleteRangeAsync());
        Assert.Equal(0, await repository.AsQuery().OnlyDeleted().SoftDeleteRangeAsync());

        Assert.DoesNotContain(_commands.Texts, t => t.TrimStart().StartsWith("UPDATE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdateRangeAsync_FollowsTheReadRules()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Note, SoftDeleteContext>(factory);

        Assert.Equal(1, await repository.AsQuery().UpdateRangeAsync(n => n.Text += "!"));
        Assert.Equal(2, await repository.AsQuery().WithDeleted().UpdateRangeAsync(n => n.Text += "?"));

        var texts = (await AllRowsAsync<Note>(factory)).Select(n => n.Text).Order().ToList();
        Assert.Equal(["alive!?", "deleted?"], texts);
    }

    #endregion

    #region Coexistence with the context's configuration

    [Fact]
    public void UnnamedContextFilter_EntityIsLeftAlone()
    {
        using var db = CreateFactory<SoftDeleteContext>().CreateDbContext();

        var filters = db.Model.FindEntityType(typeof(LegacyNote))!.GetDeclaredQueryFilters();

        Assert.True(Assert.Single(filters).IsAnonymous);
    }

    [Fact]
    public async Task UnnamedContextFilter_StillApplies()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.AddRange(new LegacyNote { Text = "shown" }, new LegacyNote { Text = "hidden" });
            await db.SaveChangesAsync();
        }

        var repository = Repository<LegacyNote, SoftDeleteContext>(factory);

        Assert.Equal("shown", Assert.Single(await repository.ToListAsync()).Text);
    }

    [Fact]
    public void NamedContextFilter_IsKeptNextToTheSoftDeleteFilter()
    {
        using var db = CreateFactory<SoftDeleteContext>().CreateDbContext();

        var names = db.Model.FindEntityType(typeof(TenantNote))!.GetDeclaredQueryFilters().Select(f => f.Key).Order();

        Assert.Equal(["SoftDelete", "Tenant"], names);
    }

    [Fact]
    public async Task ContextFilterWithTheSameName_Wins()
    {
        var factory = CreateFactory<SoftDeleteContext>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.Add(new ReplacedFilterNote { DeletedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await Repository<ReplacedFilterNote, SoftDeleteContext>(factory).CountAsync());
    }

    [Fact]
    public async Task EnableSoftDeleteFilterFalse_ShowsSoftDeletedRows()
    {
        var factory = CreateFactory<OptedOutContext>();
        await SeedNotesAsync(factory);

        Assert.Equal(2, await Repository<Note, OptedOutContext>(factory).CountAsync());
    }

    [Fact]
    public async Task PlainContext_UseZonitSoftDeleteFilter()
    {
        var factory = CreateFactory<PlainContext>();
        await SeedNotesAsync(factory);
        var repository = Repository<Note, PlainContext>(factory);

        Assert.Equal(1, await repository.CountAsync());
        Assert.Equal(2, await repository.AsQuery().WithDeleted().CountAsync());
    }

    #endregion

    /// <summary>
    /// Records the text of every reader command.
    /// </summary>
    private sealed class CommandLog : DbCommandInterceptor
    {
        private readonly List<string> _texts = [];

        public IReadOnlyList<string> Texts
        {
            get
            {
                lock (_texts)
                    return [.. _texts];
            }
        }

        public void Clear()
        {
            lock (_texts)
                _texts.Clear();
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            lock (_texts)
                _texts.Add(command.CommandText);

            return ValueTask.FromResult(result);
        }
    }
}
