using System.Diagnostics.CodeAnalysis;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// What EF Core keeps of a context type for trimming and Native AOT: the annotation of <c>TContext</c> on
/// <c>IDbContextFactory&lt;TContext&gt;</c> and <c>AddDbContextFactory&lt;TContext&gt;</c>. A generic parameter that reaches
/// one of them carries the same annotation; for a concrete context type the trimmer keeps the members by itself.
/// </summary>
internal static class DbContextMembers
{
    public const DynamicallyAccessedMemberTypes Required =
        DynamicallyAccessedMemberTypes.PublicConstructors
        | DynamicallyAccessedMemberTypes.NonPublicConstructors
        | DynamicallyAccessedMemberTypes.PublicProperties;
}
