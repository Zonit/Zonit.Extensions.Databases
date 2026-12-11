using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// Adds the <see cref="SoftDeleteQueryFilter.Name"/> query filter (<c>DeletedAt == null</c>) to every entity type
/// implementing <see cref="ISoftDeletable"/>.
/// </summary>
/// <remarks>
/// <para>
/// Runs when the model is finalized, after <c>OnModelCreating</c>. A filter the context configures under the same name
/// (<c>HasQueryFilter(SoftDeleteQueryFilter.Name, ...)</c>) is kept instead, which is also how to change or disable
/// (<c>e =&gt; true</c>) it for one entity type.
/// </para>
/// <para>Entity types that are skipped:</para>
/// <list type="bullet">
/// <item>types with an unnamed filter (<c>HasQueryFilter(e =&gt; ...)</c>): EF Core cannot combine an unnamed filter
/// with named ones. Add <c>DeletedAt == null</c> to that filter, or make it a named filter;</item>
/// <item>derived types: EF Core only accepts filters on the root of a hierarchy, so the root must implement
/// <see cref="ISoftDeletable"/>;</item>
/// <item>owned types, which cannot have filters;</item>
/// <item>types without a mapped <c>DeletedAt</c> property.</item>
/// </list>
/// </remarks>
[RequiresUnreferencedCode("EF Core isn't fully compatible with trimming.")]
[RequiresDynamicCode("EF Core isn't fully compatible with NativeAOT.")]
internal sealed class SoftDeleteQueryFilterConvention : IModelFinalizingConvention
{
    /// <inheritdoc />
    public void ProcessModelFinalizing(
        IConventionModelBuilder modelBuilder,
        IConventionContext<IConventionModelBuilder> context)
    {
        foreach (var entityType in modelBuilder.Metadata.GetEntityTypes())
        {
            if (entityType.BaseType is not null
                || entityType.IsOwned()
                || !typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType)
                || entityType.FindProperty(nameof(ISoftDeletable.DeletedAt)) is null)
            {
                continue;
            }

            // EF Core cannot combine an unnamed filter with named ones; a filter with our name is the context's own
            // (this convention runs once, after OnModelCreating), and it wins.
            if (entityType.GetDeclaredQueryFilters().Any(filter => filter.IsAnonymous)
                || entityType.FindDeclaredQueryFilter(SoftDeleteQueryFilter.Name) is not null)
            {
                continue;
            }

            entityType.Builder.HasQueryFilter(
                SoftDeleteQueryFilter.Name,
                SoftDeleteExpressions.NotDeleted(entityType.ClrType));
        }
    }
}

/// <summary>
/// <c>DeletedAt</c> predicates for <see cref="ISoftDeletable"/> entities.
/// </summary>
[RequiresDynamicCode("Builds a lambda for a runtime entity type.")]
internal static class SoftDeleteExpressions
{
    private static readonly PropertyInfo DeletedAtProperty =
        typeof(ISoftDeletable).GetProperty(nameof(ISoftDeletable.DeletedAt))!;

    /// <summary>
    /// <c>e =&gt; ((ISoftDeletable)e).DeletedAt == null</c> for <paramref name="entityType"/>.
    /// </summary>
    public static LambdaExpression NotDeleted(Type entityType)
    {
        var entity = Expression.Parameter(entityType, "e");
        return Expression.Lambda(Expression.Equal(DeletedAt(entity), NullDeletedAt()), entity);
    }

    /// <summary>
    /// <c>e =&gt; ((ISoftDeletable)e).DeletedAt != null</c>, built once per entity type.
    /// </summary>
    public static Expression<Func<TEntity, bool>> Deleted<TEntity>()
        => DeletedOf<TEntity>.Predicate;

    [RequiresDynamicCode("Builds a lambda for a runtime entity type.")]
    private static class DeletedOf<TEntity>
    {
        public static readonly Expression<Func<TEntity, bool>> Predicate = Build();

        private static Expression<Func<TEntity, bool>> Build()
        {
            var entity = Expression.Parameter(typeof(TEntity), "e");
            return Expression.Lambda<Func<TEntity, bool>>(Expression.NotEqual(DeletedAt(entity), NullDeletedAt()), entity);
        }
    }

    // The interface cast is how EF Core translates a member of an implemented interface: it becomes the mapped column.
    private static MemberExpression DeletedAt(ParameterExpression entity)
        => Expression.Property(Expression.Convert(entity, typeof(ISoftDeletable)), DeletedAtProperty);

    private static ConstantExpression NullDeletedAt()
        => Expression.Constant(null, typeof(DateTimeOffset?));
}
