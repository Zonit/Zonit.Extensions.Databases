using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.SqlServer.Extensions;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// #4: tracking problems on edit and delete. Up to 1.1.x <c>UpdateAsync(entity)</c> and <c>DeleteAsync(entity)</c>
/// attached the whole loaded graph (so two copies of one row threw and related rows were overwritten), and the other
/// edits marked every column modified (so a concurrent change to another column was lost).
/// </summary>
public sealed class EditDeleteTrackingTests : IDisposable
{
    private static readonly Guid Ann = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid PostId = new("00000000-0000-0000-0000-000000000001");

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly List<string> _commands = [];

    public EditDeleteTrackingTests()
    {
        _connection.Open();

        using var db = CreateFactory().CreateDbContext();
        db.Database.EnsureCreated();

        var ann = new Author { Id = Ann, Name = "Ann" };
        db.Authors.Add(ann);
        db.Posts.Add(new Post
        {
            Id = PostId,
            Title = "Hello",
            Seo = new Seo { Description = "first" },
            Links = [new Link { Url = "https://a.example" }],
            Comments =
            [
                new Comment { Id = Guid.NewGuid(), Text = "one", AuthorId = Ann },
                new Comment { Id = Guid.NewGuid(), Text = "two", AuthorId = Ann },
            ],
        });
        db.SaveChanges();

        _commands.Clear();
    }

    public void Dispose() => _connection.Dispose();

    // === UpdateAsync(entity) ===

    [Fact]
    public async Task Update_GraphWithTwoCopiesOfOneRow_Saves()
    {
        var repository = new PostRepository(CreateFactory());

        // A no-tracking read materializes Ann once per comment: two objects with one key.
        var post = await LoadPostWithCommentAuthorsAsync(repository);
        Assert.NotSame(post.Comments[0].Author, post.Comments[1].Author);

        post.Title = "Changed";
        await repository.UpdateAsync(post);

        Assert.Equal("Changed", (await ReadPostAsync()).Title);
    }

    [Fact]
    public async Task Update_LeavesRelatedRowsAlone()
    {
        var factory = CreateFactory();
        var repository = new PostRepository(factory);
        var post = await LoadPostWithCommentAuthorsAsync(repository);

        // Another writer renames Ann after the post was loaded.
        await using (var other = await factory.CreateDbContextAsync())
            await other.Authors.Where(a => a.Id == Ann).ExecuteUpdateAsync(s => s.SetProperty(a => a.Name, "Ann B."));
        _commands.Clear();

        post.Title = "Changed";
        post.Comments[0].Text = "edited through the graph";
        await repository.UpdateAsync(post);

        await using var db = await factory.CreateDbContextAsync();
        Assert.Equal("Ann B.", (await db.Authors.SingleAsync()).Name);
        Assert.DoesNotContain(await db.Comments.Select(c => c.Text).ToListAsync(), t => t == "edited through the graph");
        Assert.DoesNotContain(_commands, sql => sql.Contains("UPDATE \"Authors\"", StringComparison.Ordinal) || sql.Contains("UPDATE \"Comments\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Update_WritesOwnedColumns()
    {
        var repository = new PostRepository(CreateFactory());
        var post = (await repository.GetByIdAsync(PostId))!;

        post.Seo.Description = "second";
        await repository.UpdateAsync(post);

        Assert.Equal("second", (await ReadPostAsync()).Seo.Description);
    }

    [Fact]
    public async Task Update_OwnedCollection_AddsNewItemsAndWritesChangedOnes()
    {
        var repository = new PostRepository(CreateFactory());
        var post = (await repository.GetByIdAsync(PostId))!;

        post.Links[0].Url = "https://a2.example";
        post.Links.Add(new Link { Url = "https://b.example" });
        await repository.UpdateAsync(post);

        Assert.Equal(["https://a2.example", "https://b.example"], (await ReadPostAsync()).Links.Select(l => l.Url).Order());
    }

    // === UpdateAsync(id, action) ===

    [Fact]
    public async Task UpdateById_WritesOnlyTheChangedColumn()
    {
        var factory = CreateFactory();
        var repository = new PostRepository(factory);

        await repository.UpdateAsync(PostId, post =>
        {
            RenameConcurrently(factory, "Renamed");
            post.Hits = 5;
        });

        var row = await ReadPostAsync();
        Assert.Equal(5, row.Hits);
        Assert.Equal("Renamed", row.Title);
    }

    [Fact]
    public async Task UpdateById_ContextDefaultsToNoTracking_StillUpdates()
    {
        var repository = new PostRepository(CreateFactory(QueryTrackingBehavior.NoTracking));

        await repository.UpdateAsync(PostId, post => post.Hits = 9);

        Assert.Equal(9, (await ReadPostAsync()).Hits);
    }

    // === Upsert ===

    [Fact]
    public async Task Upsert_ExistingRow_ContextDefaultsToNoTracking_Updates()
    {
        var repository = new PostRepository(CreateFactory(QueryTrackingBehavior.NoTracking));

        await repository.UpsertAsync(new Post { Id = PostId, Title = "Upserted", Seo = new Seo { Description = "first" } });

        Assert.Equal("Upserted", (await ReadPostAsync()).Title);
    }

    [Fact]
    public async Task Upsert_ExistingRow_WritesOwnedChanges()
    {
        var repository = new PostRepository(CreateFactory());
        var post = (await repository.GetByIdAsync(PostId))!;

        post.Title = "Upserted";
        post.Seo.Description = "second";
        post.Links[0].Url = "https://a2.example";
        post.Links.Add(new Link { Url = "https://b.example" });
        await repository.UpsertAsync(post);

        var row = await ReadPostAsync();
        Assert.Equal("Upserted", row.Title);
        Assert.Equal("second", row.Seo.Description);
        Assert.Equal(["https://a2.example", "https://b.example"], row.Links.Select(l => l.Url).Order());
    }

    [Fact]
    public async Task Upsert_ExistingRow_LeavesRelatedRowsAlone()
    {
        var repository = new PostRepository(CreateFactory());
        var post = await LoadPostWithCommentAuthorsAsync(repository);

        post.Title = "Upserted";
        post.Comments[0].Text = "edited through the graph";
        await repository.UpsertAsync(post);

        Assert.Equal("Upserted", (await ReadPostAsync()).Title);
        Assert.DoesNotContain(_commands, sql => sql.Contains("UPDATE \"Comments\"", StringComparison.Ordinal) || sql.Contains("UPDATE \"Authors\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Upsert_NewRow_WithALoadedNavigation_InsertsOnlyTheRow()
    {
        var repository = new PostRepository(CreateFactory());
        var loaded = await LoadPostWithCommentAuthorsAsync(repository);
        var id = Guid.NewGuid();

        // The comments (and their author) exist: inserting the graph failed on their primary keys.
        await repository.UpsertAsync(new Post { Id = id, Title = "New", Seo = new Seo { Description = "new" }, Comments = loaded.Comments });

        await using var db = await CreateFactory().CreateDbContextAsync();
        Assert.Equal("New", (await db.Posts.SingleAsync(p => p.Id == id)).Title);
        Assert.Equal(2, await db.Comments.CountAsync());
        Assert.All(await db.Comments.ToListAsync(), comment => Assert.Equal(PostId, comment.PostId));
    }

    [Fact]
    public async Task Upsert_NewRowWithoutKey_InsertsWithAGeneratedKey()
    {
        var repository = new PostRepository(CreateFactory());

        var post = await repository.UpsertAsync(new Post { Title = "Keyless", Seo = new Seo { Description = "new" } });

        // No lookup: a key that is not set yet cannot match a row.
        Assert.DoesNotContain(_commands, sql => sql.TrimStart().StartsWith("SELECT", StringComparison.Ordinal));
        Assert.NotEqual(Guid.Empty, post.Id);
        await using var db = await CreateFactory().CreateDbContextAsync();
        Assert.Equal("Keyless", (await db.Posts.SingleAsync(p => p.Id == post.Id)).Title);
    }

    // === Soft delete and restore ===

    [Fact]
    public async Task SoftDelete_Entity_WritesOnlyWhatDeletingChanged()
    {
        var factory = CreateFactory();
        var repository = new PostRepository(factory);
        var post = (await repository.GetByIdAsync(PostId))!;

        RenameConcurrently(factory, "Renamed");

        Assert.True(await repository.SoftDeleteAsync(post));

        var row = await ReadPostAsync();
        Assert.NotNull(row.DeletedAt);
        Assert.Equal("Renamed", row.Title);
        Assert.Equal("first [deleted]", row.Seo.Description); // set by OnSoftDelete
    }

    [Fact]
    public async Task SoftDelete_Entity_GraphWithTwoCopiesOfOneRow_Deletes()
    {
        var repository = new PostRepository(CreateFactory());
        var post = await LoadPostWithCommentAuthorsAsync(repository);

        Assert.True(await repository.SoftDeleteAsync(post));

        Assert.NotNull((await ReadPostAsync()).DeletedAt);
    }

    [Fact]
    public async Task SoftDelete_ById_ContextDefaultsToNoTracking_WritesOnlyDeletedAt()
    {
        var repository = new PostRepository(CreateFactory(QueryTrackingBehavior.NoTracking));

        Assert.True(await repository.SoftDeleteAsync(PostId));

        Assert.NotNull((await ReadPostAsync()).DeletedAt);
        Assert.All(PostUpdates(), sql => Assert.DoesNotContain("\"Title\"", sql, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Restore_ContextDefaultsToNoTracking_WritesOnlyDeletedAt()
    {
        var factory = CreateFactory(QueryTrackingBehavior.NoTracking);
        var repository = new PostRepository(factory);
        await repository.SoftDeleteAsync(PostId);
        _commands.Clear();

        Assert.True(await repository.RestoreAsync(PostId));

        Assert.Null((await ReadPostAsync()).DeletedAt);
        var update = Assert.Single(PostUpdates());
        Assert.DoesNotContain("\"Title\"", update, StringComparison.Ordinal);
    }

    // === Hard delete ===

    [Fact]
    public async Task HardDelete_Entity_GraphWithTwoCopiesOfOneRow_Deletes()
    {
        var repository = new PostRepository(CreateFactory());
        var post = await LoadPostWithCommentAuthorsAsync(repository);

        Assert.True(await repository.DeleteAsync(post));

        await using var db = await CreateFactory().CreateDbContextAsync();
        Assert.False(await db.Posts.IgnoreQueryFilters().AnyAsync());
        Assert.False(await db.Comments.AnyAsync()); // the database cascades
        Assert.True(await db.Authors.AnyAsync());
    }

    [Fact]
    public async Task HardDelete_Entity_WithoutGraph_Deletes()
    {
        var repository = new PostRepository(CreateFactory());
        var post = (await repository.GetByIdAsync(PostId))!;

        Assert.True(await repository.DeleteAsync(post));

        await using var db = await CreateFactory().CreateDbContextAsync();
        Assert.False(await db.Posts.IgnoreQueryFilters().AnyAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM \"Link\"").SingleAsync());
    }

    [Fact]
    public async Task HardDelete_Entity_MissingRow_ReturnsFalse()
    {
        var repository = new PostRepository(CreateFactory());

        Assert.False(await repository.DeleteAsync(new Post { Id = Guid.NewGuid(), Title = "Never saved" }));
    }

    [Fact]
    public async Task HardDelete_ById_RowGoneBeforeTheSave_ReturnsFalse()
    {
        // Another writer removes the row after the lookup: the DELETE affects no row.
        var repository = new PostRepository(CreateFactory(beforeSave: DeleteThePostConcurrently));

        Assert.False(await repository.DeleteAsync(PostId));
    }

    [Fact]
    public async Task HardDelete_Entity_ChangedConcurrencyToken_Throws()
    {
        var factory = CreateFactory();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.Notes.Add(new Note { Id = PostId, Text = "one", Version = 1 });
            await db.SaveChangesAsync();
        }

        var repository = new NoteRepository(factory);
        var note = (await repository.GetByIdAsync(PostId))!;
        await using (var other = await factory.CreateDbContextAsync())
            await other.Notes.ExecuteUpdateAsync(s => s.SetProperty(n => n.Version, 2));

        // The row exists: a changed token is a real conflict, not a missing row.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => repository.DeleteAsync(note));
    }

    // === Helpers ===

    private void DeleteThePostConcurrently()
    {
        using var other = CreateFactory().CreateDbContext();
        other.Comments.ExecuteDelete();
        other.Posts.IgnoreQueryFilters().ExecuteDelete();
    }

    private static Task<Post> LoadPostWithCommentAuthorsAsync(PostRepository repository)
        => repository.Include(p => p.Comments).ThenInclude(c => c.Author).FirstOrDefaultAsync()!;

    private static void RenameConcurrently(IDbContextFactory<BlogContext> factory, string title)
    {
        using var other = factory.CreateDbContext();
        other.Posts.IgnoreQueryFilters().Where(p => p.Id == PostId).ExecuteUpdate(s => s.SetProperty(p => p.Title, title));
    }

    private async Task<Post> ReadPostAsync()
    {
        await using var db = await CreateFactory().CreateDbContextAsync();
        return await db.Posts.IgnoreQueryFilters().AsNoTracking().SingleAsync();
    }

    private List<string> PostUpdates()
        => _commands.Where(sql => sql.TrimStart().StartsWith("UPDATE \"Posts\"", StringComparison.Ordinal)).ToList();

    private IDbContextFactory<BlogContext> CreateFactory(
        QueryTrackingBehavior tracking = QueryTrackingBehavior.TrackAll,
        Action? beforeSave = null)
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<BlogContext>(options => options
            .UseSqlite(_connection)
            .UseQueryTrackingBehavior(tracking)
            .AddInterceptors(new CommandCapture(_commands), new BeforeSave(beforeSave)));

        return services.BuildServiceProvider().GetRequiredService<IDbContextFactory<BlogContext>>();
    }

    // === Model ===

    public sealed class Author
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    public sealed class Post : ISoftDeletable
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public int Hits { get; set; }
        public Seo Seo { get; set; } = new();
        public List<Link> Links { get; set; } = [];
        public List<Comment> Comments { get; set; } = [];
        public DateTimeOffset? DeletedAt { get; set; }

        public void OnSoftDelete() => Seo.Description += " [deleted]";
    }

    /// <summary>Owned, in the Posts table.</summary>
    public sealed class Seo
    {
        public string Description { get; set; } = "";
    }

    /// <summary>Owned collection, in its own table.</summary>
    public sealed class Link
    {
        public int Id { get; set; }
        public string Url { get; set; } = "";
    }

    public sealed class Comment
    {
        public Guid Id { get; set; }
        public string Text { get; set; } = "";
        public Guid PostId { get; set; }
        public Guid AuthorId { get; set; }
        public Author? Author { get; set; }
    }

    /// <summary>With a concurrency token.</summary>
    public sealed class Note
    {
        public Guid Id { get; set; }
        public string Text { get; set; } = "";
        [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
        public int Version { get; set; }
    }

    public sealed class BlogContext(DbContextOptions<BlogContext> options) : DbContext(options)
    {
        public DbSet<Note> Notes => Set<Note>();
        public DbSet<Author> Authors => Set<Author>();
        public DbSet<Post> Posts => Set<Post>();
        public DbSet<Comment> Comments => Set<Comment>();

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
            => configurationBuilder.UseZonitSoftDeleteFilter();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Post>().OwnsOne(p => p.Seo);
            modelBuilder.Entity<Post>().OwnsMany(p => p.Links, links =>
            {
                links.ToTable("Link");
                links.HasKey(l => l.Id); // SQLite generates a single integer key, not the default composite one
            });
            modelBuilder.Entity<Post>().HasMany(p => p.Comments).WithOne().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<Comment>().HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
        }
    }

    private sealed class PostRepository(IDbContextFactory<BlogContext> factory)
        : SqlServerRepository<Post, BlogContext>(factory, null!);

    private sealed class NoteRepository(IDbContextFactory<BlogContext> factory)
        : SqlServerRepository<Note, BlogContext>(factory, null!);

    /// <summary>Runs an action once, before the first save of a context.</summary>
    private sealed class BeforeSave(Action? action) : SaveChangesInterceptor
    {
        private Action? _action = action;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Exchange(ref _action, null)?.Invoke();
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Records the text of every command EF Core runs.</summary>
    private sealed class CommandCapture(List<string> commands) : DbCommandInterceptor
    {
        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        private void Record(DbCommand command)
        {
            lock (commands)
                commands.Add(command.CommandText);
        }
    }
}
