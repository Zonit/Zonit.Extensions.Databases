namespace Zonit.Extensions.Databases.Tests.Entities;

/// <summary>
/// Blog owner. <see cref="Blogs"/> is deliberately typed as <see cref="IEnumerable{T}"/> (backed by a field),
/// so it binds to the <c>Include(Expression&lt;Func&lt;TEntity, IEnumerable&lt;TProperty&gt;?&gt;&gt;)</c> overload.
/// </summary>
public class Author
{
    private readonly List<Blog> _blogs = [];

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid? ProfileId { get; set; }
    public AuthorProfile? Profile { get; set; }
    public IEnumerable<Blog> Blogs => _blogs;
}

public class AuthorProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Bio { get; set; } = string.Empty;
}

public class Blog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid? OwnerId { get; set; }
    public Author? Owner { get; set; }
    public List<Post> Posts { get; set; } = [];
}

public class Post
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public Guid BlogId { get; set; }
    public Blog? Blog { get; set; }
    public List<Comment> Comments { get; set; } = [];
    public List<Tag> Tags { get; set; } = [];
}

public class Tag
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public bool IsVisible { get; set; }
    public Guid PostId { get; set; }
}

public class Comment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = string.Empty;
    public Guid PostId { get; set; }
    public Post? Post { get; set; }
}
