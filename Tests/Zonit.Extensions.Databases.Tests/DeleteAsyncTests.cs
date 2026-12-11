using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Moq;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// <c>DeleteAsync</c> always removes the row, also of an <see cref="ISoftDeletable"/> entity; <c>SoftDeleteAsync</c>
/// marks it deleted and exists only for <see cref="ISoftDeletable"/> entities.
/// </summary>
public class DeleteAsyncTests
{
    #region DeleteAsync: entity without ISoftDeletable

    [Fact]
    public async Task DeleteAsync_EntityWithoutISoftDeletable_PerformsHardDelete()
    {
        // Arrange
        var factory = TestDbContextFactory.Create();
        var repository = new TestEntityRepository(factory);
        var entity = new TestEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity);

        // Assert
        Assert.True(result);
        var deleted = await repository.GetByIdAsync(entity.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task DeleteAsync_WithACancellationToken_PerformsHardDelete()
    {
        // Arrange
        var factory = TestDbContextFactory.Create();
        var repository = new TestEntityRepository(factory);
        var entity = new TestEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity, CancellationToken.None);

        // Assert
        Assert.True(result);
        var deleted = await repository.GetByIdAsync(entity.Id);
        Assert.Null(deleted);
    }

    #endregion

    #region DeleteAsync: entity with ISoftDeletable (hard delete)

    [Fact]
    public async Task DeleteAsync_SoftDeletableEntity_PerformsHardDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity);

        // Assert
        Assert.True(result);

        // Entity should be completely removed from database
        await using var context = await factory.CreateDbContextAsync();
        var deleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task DeleteAsync_ById_SoftDeletableEntity_PerformsHardDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity.Id);

        // Assert
        Assert.True(result);

        // Entity should be completely removed from database
        await using var context = await factory.CreateDbContextAsync();
        var deleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task DeleteAsync_CustomSoftDeletable_DoesNotCallOnSoftDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new CustomSoftDeletableEntityRepository(factory);
        var entity = new CustomSoftDeletableEntity { Name = "Test", Status = "Active" };
        await repository.AddAsync(entity);

        // Act
        await repository.DeleteAsync(entity);

        // Assert
        Assert.False(entity.OnSoftDeleteCalled);
        Assert.Equal("Active", entity.Status); // Status should not change
    }

    [Fact]
    public async Task DeleteAsync_ById_NotFound_ReturnsFalse()
    {
        // Arrange
        var factory = TestDbContextFactory.Create();
        var repository = new TestEntityRepository(factory);
        var nonExistentId = Guid.NewGuid();

        // Act
        var result = await repository.DeleteAsync(nonExistentId);

        // Assert
        Assert.False(result);
    }

    #endregion

    #region SoftDeleteAsync

    [Fact]
    public async Task SoftDeleteAsync_Entity_KeepsTheRowWithDeletedAt()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.SoftDeleteAsync(entity);

        // Assert
        Assert.True(result);

        // Entity should still exist in database with DeletedAt set
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.NotNull(softDeleted);
        Assert.NotNull(softDeleted!.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteAsync_Entity_SetsDeletedAtTimestamp()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        var beforeDelete = DateTimeOffset.UtcNow;

        // Act
        await repository.SoftDeleteAsync(entity);

        var afterDelete = DateTimeOffset.UtcNow;

        // Assert
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);

        Assert.NotNull(softDeleted!.DeletedAt);
        Assert.True(softDeleted.DeletedAt >= beforeDelete);
        Assert.True(softDeleted.DeletedAt <= afterDelete);
    }

    [Fact]
    public async Task SoftDeleteAsync_ByGuidId_KeepsTheRowWithDeletedAt()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.SoftDeleteAsync(entity.Id);

        // Assert
        Assert.True(result);

        // Entity should still exist in database with DeletedAt set
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.NotNull(softDeleted);
        Assert.NotNull(softDeleted!.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteAsync_ById_NotFound_ReturnsFalse()
    {
        var repository = new SoftDeletableEntityRepository(TestDbContextFactory.Create());

        Assert.False(await repository.SoftDeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SoftDeleteAsync_CustomSoftDeletable_CallsOnSoftDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new CustomSoftDeletableEntityRepository(factory);
        var entity = new CustomSoftDeletableEntity { Name = "Test", Status = "Active" };
        await repository.AddAsync(entity);

        Assert.False(entity.OnSoftDeleteCalled);

        // Act
        await repository.SoftDeleteAsync(entity);

        // Assert
        Assert.True(entity.OnSoftDeleteCalled);
        Assert.Equal("Deleted", entity.Status);
    }

    [Fact]
    public async Task SoftDeleteAsync_CustomSoftDeletable_ChangesStatusInDatabase()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new CustomSoftDeletableEntityRepository(factory);
        var entity = new CustomSoftDeletableEntity { Name = "Test", Status = "Active" };
        await repository.AddAsync(entity);

        // Act
        await repository.SoftDeleteAsync(entity);

        // Assert
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.CustomSoftDeletableEntities.FindAsync(entity.Id);

        Assert.NotNull(softDeleted);
        Assert.Equal("Deleted", softDeleted!.Status);
        Assert.NotNull(softDeleted.DeletedAt);
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_CallsOnSoftDeleteOnEachSelectedEntity()
    {
        var factory = TestDbContextFactory.Create(Guid.NewGuid().ToString());
        var repository = new CustomSoftDeletableEntityRepository(factory);
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "a" });
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "b" });
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "keep" });

        Assert.Equal(2, await repository.Where(e => e.Name != "keep").SoftDeleteRangeAsync());

        await using var context = await factory.CreateDbContextAsync();
        var rows = await context.CustomSoftDeletableEntities.OrderBy(e => e.Name).ToListAsync();
        Assert.Equal(["a", "b", "keep"], rows.Select(r => r.Name));
        Assert.All(rows.Take(2), r =>
        {
            Assert.NotNull(r.DeletedAt);
            Assert.Equal("Deleted", r.Status);
        });
        Assert.Null(rows[2].DeletedAt);
        Assert.Equal("Active", rows[2].Status);
    }

    [Fact]
    public async Task SoftDeleteRangeAsync_TakeZero_DoesNotQueryTheDatabase()
    {
        var repository = new SoftDeletableEntityRepository(new ThrowingContextFactory());

        Assert.Equal(0, await repository.Where(e => e.Name == "Test").Take(0).SoftDeleteRangeAsync());
        Assert.Equal(0, await repository.OrderBy(e => e.Name).Skip(1).Take(0).SoftDeleteRangeAsync());
    }

    #endregion

    #region Restore Tests

    [Fact]
    public async Task RestoreAsync_SoftDeletedEntity_RestoresEntity()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);
        await repository.SoftDeleteAsync(entity);

        // Act
        var result = await repository.RestoreAsync(entity.Id);

        // Assert
        Assert.True(result);

        await using var context = await factory.CreateDbContextAsync();
        var restored = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.NotNull(restored);
        Assert.Null(restored!.DeletedAt);
    }

    [Fact]
    public async Task RestoreAsync_NotSoftDeleted_ReturnsFalse()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act - try to restore non-deleted entity
        var result = await repository.RestoreAsync(entity.Id);

        // Assert
        Assert.False(result);
    }

    #endregion

    #region Provider hooks

    /// <summary>
    /// The public API cannot reach the hook for an entity without <see cref="ISoftDeletable"/> (the extensions do not
    /// compile for it); the hook still refuses it, before anything is read.
    /// </summary>
    [Fact]
    public async Task SoftDeleteHook_EntityWithoutISoftDeletable_ThrowsAndDeletesNothing()
    {
        var factory = TestDbContextFactory.Create(Guid.NewGuid().ToString());
        var repository = new TestEntityRepository(factory);
        var entity = await repository.AddAsync(new TestEntity { Name = "Test" });
        var hook = (ISoftDeleteProvider<TestEntity>)repository;

        var byEntity = await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteAsync(entity, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteAsync(entity.Id, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteAsync(7, CancellationToken.None));

        Assert.Contains("ISoftDeletable", byEntity.Message, StringComparison.Ordinal);
        Assert.NotNull(await repository.GetByIdAsync(entity.Id));
    }

    [Fact]
    public async Task SoftDeleteHook_ById_EntityWithoutISoftDeletable_ThrowsBeforeTheLookup()
    {
        var hook = (ISoftDeleteProvider<TestEntity>)new TestEntityRepository(new ThrowingContextFactory());

        await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteAsync(Guid.NewGuid(), CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteAsync(new TestEntity(), CancellationToken.None));
    }

    [Fact]
    public async Task SoftDeleteRangeHook_EntityWithoutISoftDeletable_ThrowsBeforeAnyQuery_AlsoWhenNoRowIsSelected()
    {
        var factory = TestDbContextFactory.Create(Guid.NewGuid().ToString());
        var repository = new TestEntityRepository(factory);
        await repository.AddAsync(new TestEntity { Name = "Test" });
        var throwing = new TestEntityRepository(new ThrowingContextFactory());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((ISoftDeleteRangeProvider<TestEntity>)repository.Where(e => e.Name == "Test")).SoftDeleteRangeAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((ISoftDeleteRangeProvider<TestEntity>)throwing.AsQuery()).SoftDeleteRangeAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((ISoftDeleteRangeProvider<TestEntity>)throwing.AsQuery().Take(0)).SoftDeleteRangeAsync(CancellationToken.None));

        Assert.Contains("ISoftDeletable", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, await repository.CountAsync());
    }

    [Fact]
    public async Task SoftDeleteRangeHook_ThroughAnInclude_ForwardsToTheBuilder()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        var hook = Assert.IsAssignableFrom<ISoftDeleteRangeProvider<Post>>(posts.Include(p => p.Comments));

        await Assert.ThrowsAsync<InvalidOperationException>(() => hook.SoftDeleteRangeAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((ISoftDeleteRangeProvider<Post>)posts.Include(p => p.Comments).ThenInclude(c => c.Post)).SoftDeleteRangeAsync(CancellationToken.None));
        Assert.Equal(2, await posts.CountAsync());
    }

    [Fact]
    public async Task SoftDelete_RepositoryOrQueryWithoutTheHook_ThrowsNotSupported()
    {
        var repository = new Mock<IDatabaseRepository<SoftDeletableEntity>>().Object;
        var query = new Mock<IFilterableQuery<SoftDeletableEntity>>().Object;

        await Assert.ThrowsAsync<NotSupportedException>(() => repository.SoftDeleteAsync(new SoftDeletableEntity()));
        await Assert.ThrowsAsync<NotSupportedException>(() => repository.SoftDeleteAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<NotSupportedException>(() => repository.SoftDeleteAsync(7));
        var exception = await Assert.ThrowsAsync<NotSupportedException>(() => query.SoftDeleteRangeAsync());

        Assert.Contains(nameof(ISoftDeleteRangeProvider<>), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The way the Readme gives to mock <c>SoftDeleteAsync</c>, which as an extension method cannot be set up itself.
    /// </summary>
    [Fact]
    public async Task SoftDelete_MockWithTheHook_CallsIt()
    {
        var id = Guid.NewGuid();
        var mock = new Mock<IDatabaseRepository<SoftDeletableEntity>>();
        mock.As<ISoftDeleteProvider<SoftDeletableEntity>>()
            .Setup(p => p.SoftDeleteAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        Assert.True(await mock.Object.SoftDeleteAsync(id));
        Assert.False(await mock.Object.SoftDeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SoftDelete_NullArguments_Throw()
    {
        var repository = new SoftDeletableEntityRepository(new ThrowingContextFactory());

        await Assert.ThrowsAsync<ArgumentNullException>(() => repository.SoftDeleteAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ((IDatabaseRepository<SoftDeletableEntity>)null!).SoftDeleteAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ((IExecutableQuery<SoftDeletableEntity>)null!).SoftDeleteRangeAsync());
    }

    #endregion

    #region API shape

    /// <summary>
    /// The bool <c>forceDelete</c> of 1.1.x meant the opposite of a bool "soft" flag; a bool left anywhere in these
    /// methods would let <c>DeleteAsync(entity, true)</c> compile again with a changed meaning. Each method takes the
    /// entity or the key, and a cancellation token.
    /// </summary>
    [Fact]
    public void DeleteMethods_TakeNoBoolParameter()
    {
        var methods = typeof(IDatabaseRepository<TestEntity>).GetMethods()
            .Concat(typeof(IExecutableQuery<TestEntity>).GetMethods())
            .Concat(typeof(SoftDeleteExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(ISoftDeleteProvider<TestEntity>).GetMethods())
            .Concat(typeof(ISoftDeleteRangeProvider<TestEntity>).GetMethods())
            .Where(m => m.Name.StartsWith("Delete", StringComparison.Ordinal) || m.Name.StartsWith("SoftDelete", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(
            ["DeleteAsync:3", "DeleteRangeAsync:1", "SoftDeleteAsync:6", "SoftDeleteRangeAsync:2"],
            methods.GroupBy(m => m.Name).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}:{g.Count()}"));
        Assert.All(methods, m => Assert.DoesNotContain(m.GetParameters(), p => p.ParameterType == typeof(bool)));
        Assert.All(methods, m => Assert.Equal(typeof(CancellationToken), m.GetParameters()[^1].ParameterType));
        Assert.All(methods, m => Assert.True(m.GetParameters().Length <= 3, m.ToString()));
    }

    /// <summary>
    /// No enum or other type chooses between a hard and a soft delete any more: the method name does.
    /// </summary>
    [Fact]
    public void PublicDeleteTypes_AreOnlyTheSoftDeleteOnes()
    {
        var names = typeof(ISoftDeletable).Assembly.GetExportedTypes()
            .Where(t => t.Name.Contains("Delete", StringComparison.Ordinal))
            .Select(t => t.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            ["ISoftDeleteProvider`1", "ISoftDeleteRangeProvider`1", "SoftDeleteBehavior", "SoftDeleteExtensions", "SoftDeleteQueryFilter"],
            names);
    }

    /// <summary>
    /// The compile-time guarantee: the soft-delete and restore extensions bind only for an <see cref="ISoftDeletable"/>
    /// entity.
    /// </summary>
    [Fact]
    public void SoftDeleteExtensions_AreConstrainedToISoftDeletable()
    {
        var methods = typeof(SoftDeleteExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static);

        Assert.Equal(6, methods.Length);
        Assert.Equal(2, methods.Count(m => m.Name == "RestoreAsync"));
        Assert.All(methods, m =>
        {
            Assert.True(m.Name.StartsWith("SoftDelete", StringComparison.Ordinal) || m.Name == "RestoreAsync", m.ToString());
            Assert.True(m.IsDefined(typeof(ExtensionAttribute)), m.ToString());

            var entity = Assert.Single(m.GetGenericArguments());
            Assert.Equal([typeof(ISoftDeletable)], entity.GetGenericParameterConstraints());
            Assert.True(entity.GenericParameterAttributes.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint), m.ToString());

            var receiver = m.GetParameters()[0].ParameterType;
            Assert.Contains(receiver.GetGenericTypeDefinition(), new[] { typeof(IDatabaseRepository<>), typeof(IExecutableQuery<>) });
            Assert.Equal(entity, Assert.Single(receiver.GetGenericArguments()));
        });
    }

    [Fact]
    public void SoftDeleteHooks_AreNotMembersOfTheRepositoryOrQueryClasses()
    {
        // Explicit implementations: a public SoftDeleteAsync on the class would win over the constrained extension and
        // let SoftDeleteAsync compile for any entity of a concrete repository.
        Assert.DoesNotContain(typeof(TestEntityRepository).GetMethods(), m => m.Name.StartsWith("SoftDelete", StringComparison.Ordinal));
        Assert.DoesNotContain(typeof(QueryBuilderBase<TestEntity>).GetMethods(), m => m.Name.StartsWith("SoftDelete", StringComparison.Ordinal));

        // The same for RestoreAsync, which 11.0.0-preview.3 still had on the repository interface and class.
        Assert.DoesNotContain(typeof(TestEntityRepository).GetMethods(), m => m.Name == "RestoreAsync");
        Assert.DoesNotContain(typeof(IDatabaseRepository<>).GetMethods(), m => m.Name == "RestoreAsync");
    }

    #endregion

    /// <summary>
    /// Fails every attempt to create a context, with an exception the code under test does not throw itself.
    /// </summary>
    private sealed class ThrowingContextFactory : IDbContextFactory<TestDbContext>
    {
        public TestDbContext CreateDbContext() => throw new NoContextException();
    }

    private sealed class NoContextException() : Exception("No context may be created here.");
}
