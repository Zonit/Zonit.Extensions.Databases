using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Zonit.Extensions.Databases.SqlServer;
using Zonit.Extensions.Databases.Tests.Entities;
using Zonit.Extensions.Databases.Tests.Infrastructure;

namespace Zonit.Extensions.Databases.Tests;

/// <summary>
/// 11.0: the list methods never return null. <c>ToListAsync</c> replaces <c>GetListAsync</c> and <c>SelectAsync</c>,
/// which returned null for no rows; the old names stay only as compile errors, so no call site keeps a null check
/// with a silently changed meaning.
/// </summary>
public class ToListAsyncTests
{
    [Fact]
    public async Task NoRows_EveryListMethod_ReturnsEmptyList()
    {
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateEmpty());

        Assert.Empty(await blogs.ToListAsync());
        Assert.Empty(await blogs.AsQuery().ToListAsync());
        Assert.Empty(await blogs.AsQuery().ToListAsync<Blog>());
        Assert.Empty(await blogs.AsQuery().ToListAsync(b => b.Name));
        Assert.Empty(await blogs.Where(b => b.Name == "missing").ToListAsync());
        Assert.Empty(await blogs.Include(b => b.Posts).OrderBy(b => b.Name).Skip(0).Take(10).ToListAsync());
    }

    [Fact]
    public async Task Rows_ToListAsyncWithSelector_ProjectsInTheDatabase()
    {
        var posts = new BlogRepository<Post>(BlogDatabase.CreateSeeded());

        var titles = await posts.OrderBy(p => p.Title).ToListAsync(p => new { p.Title, p.IsPublished });

        Assert.Equal(["draft", "published"], titles.Select(t => t.Title));
        Assert.Equal([false, true], titles.Select(t => t.IsPublished));
    }

    [Fact]
    public async Task CustomMappingServiceReturningNull_ToListAsyncOfDto_ReturnsEmptyList()
    {
        // The 1.1.x IMappingService contract allowed null for an empty input; a service compiled against it may still
        // return null, and ToListAsync<TDto> still returns a list.
        var services = new ServiceCollection().AddSingleton<IMappingService, NullListMappingService>().BuildServiceProvider();
        var blogs = new MappedBlogRepository(BlogDatabase.CreateEmpty(), services);

        Assert.Empty(await blogs.AsQuery().ToListAsync<string>());
    }

    public static TheoryData<Type, string, string> RemovedMethods => new()
    {
        { typeof(IExecutableQuery<>), "GetListAsync", "ToListAsync()" },
        { typeof(IExecutableQuery<>), "SelectAsync", "ToListAsync(selector)" },
        { typeof(IDatabaseRepository<>), "GetListAsync", "ToListAsync()" },
        { typeof(SqlServerRepository<>), "GetListAsync", "ToListAsync()" },
    };

    [Theory]
    [MemberData(nameof(RemovedMethods))]
    public void RemovedListMethods_AreCompileErrorsNamingTheReplacement(Type type, string name, string replacement)
    {
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Where(m => m.Name == name).ToList();

        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
        {
            var obsolete = method.GetCustomAttribute<ObsoleteAttribute>();
            Assert.NotNull(obsolete);
            Assert.True(obsolete.IsError, $"{type.Name}.{method.Name} must be an error, not a warning.");
            Assert.Contains("empty list", obsolete.Message);
            Assert.Contains(method.IsGenericMethod && name == "GetListAsync" ? "ToListAsync<TDto>()" : replacement, obsolete.Message);
        });
    }

    [Fact]
    public async Task RemovedListMethods_CalledByCodeCompiledAgainst1_1_ReturnEmptyList()
    {
        // A library compiled against 1.1.x still binds to these methods; they now return an empty list, not null.
        var blogs = new BlogRepository<Blog>(BlogDatabase.CreateEmpty());
        var query = blogs.AsQuery();
        var executable = typeof(IExecutableQuery<Blog>);

        var list = await Invoke<IReadOnlyList<Blog>>(executable.GetMethod("GetListAsync", genericParameterCount: 0, [typeof(CancellationToken)])!, query);
        var dtos = await Invoke<IReadOnlyList<Blog>>(
            executable.GetMethods().Single(m => m.Name == "GetListAsync" && m.IsGenericMethod).MakeGenericMethod(typeof(Blog)),
            query);
        var projected = await Invoke<IReadOnlyList<string>>(
            executable.GetMethod("SelectAsync")!.MakeGenericMethod(typeof(string)),
            query,
            (System.Linq.Expressions.Expression<Func<Blog, string>>)(b => b.Name));
        var fromRepository = await Invoke<IReadOnlyList<Blog>>(
            typeof(IDatabaseRepository<Blog>).GetMethod("GetListAsync", genericParameterCount: 0, [typeof(CancellationToken)])!,
            blogs);

        Assert.Empty(list);
        Assert.Empty(dtos);
        Assert.Empty(projected);
        Assert.Empty(fromRepository);
    }

    private static Task<T> Invoke<T>(MethodInfo method, object target, params object[] leading)
        => (Task<T>)method.Invoke(target, [.. leading, CancellationToken.None])!;

    private sealed class MappedBlogRepository(IDbContextFactory<BlogDbContext> contextFactory, IServiceProvider services)
        : SqlServerRepository<Blog, BlogDbContext>(contextFactory, services);

    private sealed class NullListMappingService : IMappingService
    {
        public TDto? Map<TDto>(object? entity) => default;

        public IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities) => null!;
    }
}
