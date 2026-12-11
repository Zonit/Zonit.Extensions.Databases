using System.Collections;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

internal static class CollectionTypes
{
    /// <summary>
    /// A type a navigation or projection can load several rows into. <see cref="string"/> and <c>byte[]</c> are
    /// enumerable but are column values.
    /// </summary>
    public static bool IsCollection(Type type)
        => type != typeof(string) && type != typeof(byte[]) && typeof(IEnumerable).IsAssignableFrom(type);
}
