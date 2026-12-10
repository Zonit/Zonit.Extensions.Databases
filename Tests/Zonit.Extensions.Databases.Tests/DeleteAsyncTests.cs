using Microsoft.EntityFrameworkCore;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// Tests for DeleteAsync with soft delete functionality.
/// </summary>
public class DeleteAsyncTests
{
    #region Entity Without ISoftDeletable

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
    public async Task DeleteAsync_EntityWithoutISoftDeletable_HardMode_PerformsHardDelete()
    {
        // Arrange
        var factory = TestDbContextFactory.Create();
        var repository = new TestEntityRepository(factory);
        var entity = new TestEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity, DeleteMode.Hard);

        // Assert
        Assert.True(result);
        var deleted = await repository.GetByIdAsync(entity.Id);
        Assert.Null(deleted);
    }

    #endregion

    #region Entity With ISoftDeletable - DeleteMode.Soft

    [Fact]
    public async Task DeleteAsync_SoftDeletableEntity_PerformsSoftDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity, DeleteMode.Soft);

        // Assert
        Assert.True(result);

        // Entity should still exist in database with DeletedAt set
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.NotNull(softDeleted);
        Assert.NotNull(softDeleted!.DeletedAt);
    }

    [Fact]
    public async Task DeleteAsync_SoftDeletableEntity_SetsDeletedAtTimestamp()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        var beforeDelete = DateTimeOffset.UtcNow;

        // Act
        await repository.DeleteAsync(entity, DeleteMode.Soft);

        var afterDelete = DateTimeOffset.UtcNow;

        // Assert
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);

        Assert.NotNull(softDeleted!.DeletedAt);
        Assert.True(softDeleted.DeletedAt >= beforeDelete);
        Assert.True(softDeleted.DeletedAt <= afterDelete);
    }

    #endregion

    #region Entity With ISoftDeletable - Default (Hard Delete)

    [Fact]
    public async Task DeleteAsync_SoftDeletableEntity_ByDefault_PerformsHardDelete()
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
    public async Task DeleteAsync_ById_SoftDeletableEntity_ByDefault_PerformsHardDelete()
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

    #endregion

    #region Custom OnSoftDelete Implementation

    [Fact]
    public async Task DeleteAsync_CustomSoftDeletable_CallsOnSoftDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new CustomSoftDeletableEntityRepository(factory);
        var entity = new CustomSoftDeletableEntity { Name = "Test", Status = "Active" };
        await repository.AddAsync(entity);

        Assert.False(entity.OnSoftDeleteCalled);

        // Act
        await repository.DeleteAsync(entity, DeleteMode.Soft);

        // Assert
        Assert.True(entity.OnSoftDeleteCalled);
        Assert.Equal("Deleted", entity.Status);
    }

    [Fact]
    public async Task DeleteAsync_CustomSoftDeletable_ChangesStatusInDatabase()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new CustomSoftDeletableEntityRepository(factory);
        var entity = new CustomSoftDeletableEntity { Name = "Test", Status = "Active" };
        await repository.AddAsync(entity);

        // Act
        await repository.DeleteAsync(entity, DeleteMode.Soft);

        // Assert
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.CustomSoftDeletableEntities.FindAsync(entity.Id);

        Assert.NotNull(softDeleted);
        Assert.Equal("Deleted", softDeleted!.Status);
        Assert.NotNull(softDeleted.DeletedAt);
    }

    [Fact]
    public async Task DeleteAsync_CustomSoftDeletable_ByDefault_DoesNotCallOnSoftDelete()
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

    #endregion

    #region Delete By Id

    [Fact]
    public async Task DeleteAsync_ById_SoftDeletableEntity_PerformsSoftDelete()
    {
        // Arrange
        var dbName = Guid.NewGuid().ToString();
        var factory = TestDbContextFactory.Create(dbName);
        var repository = new SoftDeletableEntityRepository(factory);
        var entity = new SoftDeletableEntity { Name = "Test" };
        await repository.AddAsync(entity);

        // Act
        var result = await repository.DeleteAsync(entity.Id, DeleteMode.Soft);

        // Assert
        Assert.True(result);

        // Entity should still exist in database with DeletedAt set
        await using var context = await factory.CreateDbContextAsync();
        var softDeleted = await context.SoftDeletableEntities.FindAsync(entity.Id);
        Assert.NotNull(softDeleted);
        Assert.NotNull(softDeleted!.DeletedAt);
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
        await repository.DeleteAsync(entity, DeleteMode.Soft);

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

    #region DeleteMode

    [Fact]
    public async Task SoftMode_EntityWithoutISoftDeletable_ThrowsAndDeletesNothing()
    {
        var factory = TestDbContextFactory.Create(Guid.NewGuid().ToString());
        var repository = new TestEntityRepository(factory);
        var entity = await repository.AddAsync(new TestEntity { Name = "Test" });

        var byEntity = await Assert.ThrowsAsync<ArgumentException>(() => repository.DeleteAsync(entity, DeleteMode.Soft));
        var byId = await Assert.ThrowsAsync<ArgumentException>(() => repository.DeleteAsync(entity.Id, DeleteMode.Soft));
        var byRange = await Assert.ThrowsAsync<ArgumentException>(() => repository.Where(e => e.Name == "Test").DeleteRangeAsync(DeleteMode.Soft));

        Assert.All(new[] { byEntity, byId, byRange }, e => Assert.Equal("mode", e.ParamName));
        Assert.Contains("ISoftDeletable", byEntity.Message, StringComparison.Ordinal);
        Assert.NotNull(await repository.GetByIdAsync(entity.Id));
    }

    [Fact]
    public async Task SoftMode_Range_NotSoftDeletable_ThrowsAlsoWhenNoRowIsSelected()
    {
        var repository = new TestEntityRepository(TestDbContextFactory.Create());

        await Assert.ThrowsAsync<ArgumentException>(() => repository.AsQuery().Take(0).DeleteRangeAsync(DeleteMode.Soft));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.DeleteAsync(Guid.NewGuid(), DeleteMode.Soft));
    }

    [Fact]
    public async Task UndefinedMode_Throws()
    {
        var repository = new SoftDeletableEntityRepository(TestDbContextFactory.Create());
        var entity = await repository.AddAsync(new SoftDeletableEntity { Name = "Test" });

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.DeleteAsync(entity, (DeleteMode)7));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.DeleteAsync(entity.Id, (DeleteMode)7));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => repository.AsQuery().DeleteRangeAsync((DeleteMode)7));
    }

    [Fact]
    public async Task SoftMode_Range_CallsOnSoftDeleteOnEachSelectedEntity()
    {
        var factory = TestDbContextFactory.Create(Guid.NewGuid().ToString());
        var repository = new CustomSoftDeletableEntityRepository(factory);
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "a" });
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "b" });
        await repository.AddAsync(new CustomSoftDeletableEntity { Name = "keep" });

        Assert.Equal(2, await repository.Where(e => e.Name != "keep").DeleteRangeAsync(DeleteMode.Soft));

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

    /// <summary>
    /// The bool <c>forceDelete</c> meant the opposite of a bool "soft" flag; a bool left anywhere in these methods
    /// would let <c>DeleteAsync(entity, true)</c> compile again with a changed meaning.
    /// </summary>
    [Fact]
    public void DeleteMethods_TakeNoBoolParameter()
    {
        var methods = typeof(IDatabaseRepository<TestEntity>).GetMethods()
            .Concat(typeof(IExecutableQuery<TestEntity>).GetMethods())
            .Where(m => m.Name is "DeleteAsync" or "DeleteRangeAsync")
            .ToList();

        Assert.Equal(5, methods.Count);
        Assert.All(methods, m => Assert.DoesNotContain(m.GetParameters(), p => p.ParameterType == typeof(bool)));
        Assert.All(methods.Where(m => m.GetParameters().Any(p => p.Name == "mode")),
            m => Assert.Equal(DeleteMode.Hard, m.GetParameters().Single(p => p.Name == "mode").DefaultValue));
    }

    #endregion
}
