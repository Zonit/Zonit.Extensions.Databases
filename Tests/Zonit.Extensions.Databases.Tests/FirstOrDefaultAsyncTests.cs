using System.Reflection;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// 11.0: <c>GetAsync</c> and <c>GetFirstAsync</c> were one operation under two names. It is
/// <c>FirstOrDefaultAsync</c>, as in LINQ and EF Core; the old names stay only as compile errors naming it.
/// </summary>
public class FirstOrDefaultAsyncTests
{
    [Fact]
    public async Task FirstOrDefaultAsync_ReturnsTheFirstRowInOrder_OrNull()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        Assert.Equal("draft", (await posts.OrderBy(p => p.Title).FirstOrDefaultAsync())?.Title);
        Assert.Equal("published", (await posts.OrderByDescending(p => p.Title).FirstOrDefaultAsync())?.Title);
        Assert.Equal("published", (await posts.Where(p => p.IsPublished).FirstOrDefaultAsync<Post>())?.Title);
        Assert.Null(await posts.Where(p => p.Title == "missing").FirstOrDefaultAsync());
        Assert.NotNull(await posts.FirstOrDefaultAsync());
        Assert.Null(await new BlogRepository<Post>(BlogDatabase.CreateEmpty()).FirstOrDefaultAsync());
    }

    public static TheoryData<Type, string> RemovedMethods => new()
    {
        { typeof(IExecutableQuery<>), "GetAsync" },
        { typeof(IExecutableQuery<>), "GetFirstAsync" },
        { typeof(IDatabaseRepository<>), "GetFirstAsync" },
        { typeof(SqlServerRepository<>), "GetFirstAsync" },
    };

    [Theory]
    [MemberData(nameof(RemovedMethods))]
    public void RemovedSingleRowMethods_AreCompileErrorsNamingFirstOrDefaultAsync(Type type, string name)
    {
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name).ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
        {
            var obsolete = method.GetCustomAttribute<ObsoleteAttribute>();
            Assert.NotNull(obsolete);
            Assert.True(obsolete.IsError, $"{type.Name}.{method.Name} must be an error, not a warning.");
            Assert.Contains(method.IsGenericMethod ? "FirstOrDefaultAsync<TDto>()" : "FirstOrDefaultAsync()", obsolete.Message);
        });
    }

    [Fact]
    public async Task RemovedSingleRowMethods_CalledByOlderCompiledCode_ReturnTheSameRow()
    {
        // A library compiled against an earlier 11.0 preview still binds to these methods; they forward to
        // FirstOrDefaultAsync.
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());
        var query = posts.Where(p => p.IsPublished);
        var executable = typeof(IExecutableQuery<Post>);

        foreach (var name in new[] { "GetAsync", "GetFirstAsync" })
        {
            var plain = await Invoke<Post?>(executable.GetMethod(name, genericParameterCount: 0, [typeof(CancellationToken)])!, query);
            var dto = await Invoke<Post?>(
                executable.GetMethods().Single(m => m.Name == name && m.IsGenericMethod).MakeGenericMethod(typeof(Post)),
                query);

            Assert.Equal("published", plain?.Title);
            Assert.Equal("published", dto?.Title);
        }

        var fromRepository = await Invoke<Post?>(
            typeof(IDatabaseRepository<Post>).GetMethod("GetFirstAsync", genericParameterCount: 0, [typeof(CancellationToken)])!,
            posts);
        Assert.NotNull(fromRepository);
    }

    private static Task<T> Invoke<T>(MethodInfo method, object target)
        => (Task<T>)method.Invoke(target, [CancellationToken.None])!;
}
