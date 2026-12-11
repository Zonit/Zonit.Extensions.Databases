using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;

namespace Zonit.Extensions.Databases.EntityFrameworkCore;

/// <summary>
/// The key of the keyed <see cref="IDatabaseExtension"/> for an extension type, which <c>AddDatabaseExtension</c>
/// registers and the query builder resolves: <c>"Extension:" + FullName</c>. Applications that register the keyed
/// service themselves use this format.
/// </summary>
internal static class DatabaseExtensionKey
{
    public static string Of(Type extensionType) => $"Extension:{extensionType.FullName}";
}

/// <summary>
/// What an <c>.Extension(x =&gt; x.Property)</c> loads: the property, the <c>Guid</c> <c>{Property}Id</c> that holds the
/// id, and how to find the provider. Built once per declaring type and property.
/// </summary>
[RequiresUnreferencedCode("Extension loading reads the entity's properties by reflection.")]
[RequiresDynamicCode("Extension loading builds the IDatabaseExtension<T> type of the property.")]
internal sealed class ExtensionTarget
{
    private static readonly ConcurrentDictionary<(Type Type, string Property), ExtensionTarget> Cache = new();

    private readonly string _key;
    private readonly Type _providerType;
    private readonly Type _declaringType;

    private ExtensionTarget(Type declaringType, PropertyInfo property, PropertyInfo foreignKey)
    {
        _declaringType = declaringType;
        Property = property;
        ForeignKey = foreignKey;
        _key = DatabaseExtensionKey.Of(property.PropertyType);
        _providerType = typeof(IDatabaseExtension<>).MakeGenericType(property.PropertyType);
    }

    public PropertyInfo Property { get; }


    public PropertyInfo ForeignKey { get; }

    /// <summary>
    /// The target of <paramref name="expression"/>, a lambda over <paramref name="declaringType"/> that selects one of
    /// its properties.
    /// </summary>
    public static ExtensionTarget For(LambdaExpression expression, Type declaringType)
    {
        var body = expression.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert
            ? convert.Operand
            : expression.Body;

        if (body is not MemberExpression { Member: PropertyInfo property } member
            || member.Expression != expression.Parameters[0])
        {
            throw new InvalidOperationException(
                $".Extension({expression}) on {declaringType.Name} must select a property of the entity, "
                + "for example .Extension(x => x.User).");
        }

        return Cache.GetOrAdd((declaringType, property.Name), static (key, property) => Create(key.Type, property), property);
    }

    private static ExtensionTarget Create(Type declaringType, PropertyInfo property)
    {
        if (!property.CanWrite)
        {
            throw new InvalidOperationException(
                $".Extension(x => x.{property.Name}) on {declaringType.Name}: the property has no setter.");
        }

        var foreignKey = declaringType.GetProperty(property.Name + "Id");
        if (foreignKey is null || (foreignKey.PropertyType != typeof(Guid) && foreignKey.PropertyType != typeof(Guid?)))
        {
            throw new InvalidOperationException(
                $".Extension(x => x.{property.Name}) on {declaringType.Name} needs a Guid or Guid? property "
                + $"{property.Name}Id that holds the id to load.");
        }

        return new ExtensionTarget(declaringType, property, foreignKey);
    }

    /// <summary>
    /// The provider registered with <c>AddDatabaseExtension</c> (keyed), else an
    /// <see cref="IDatabaseExtension{TExtension}"/> registered directly.
    /// </summary>
    public IDatabaseExtension ResolveProvider(IServiceProvider services)
        => services.GetKeyedService<IDatabaseExtension>(_key)
           ?? services.GetService(_providerType) as IDatabaseExtension
           ?? throw new InvalidOperationException(
               $"No IDatabaseExtension<{Property.PropertyType.Name}> is registered for .Extension(x => x.{Property.Name}) "
               + $"on {_declaringType.Name}. Register one with "
               + $"services.AddDatabaseExtension<{Property.PropertyType.Name}, TImplementation>().");
}

/// <summary>
/// The navigation of an <c>.Extension(navigation, property)</c>: the properties from the queried entity to the related
/// entities, read by reflection on the loaded rows (nothing is compiled). <c>x =&gt; x.Team</c>, <c>x =&gt; x.Post.Blog</c>,
/// <c>x =&gt; x.Teams</c>, <c>x =&gt; x.Teams.SelectMany(t =&gt; t.Members)</c>, <c>x =&gt; x.Teams.Select(t =&gt; t.Lead)</c>.
/// </summary>
[RequiresUnreferencedCode("Extension loading reads the entity's properties by reflection.")]
internal sealed class NavigationPath
{
    private static readonly ConcurrentDictionary<string, NavigationPath> Cache = new();

    private readonly LambdaExpression _expression;

    private NavigationPath(LambdaExpression expression, IReadOnlyList<PropertyInfo> steps)
    {
        _expression = expression;
        Steps = steps;
    }

    /// <summary>
    /// The properties of the path, from the queried entity on.
    /// </summary>
    public IReadOnlyList<PropertyInfo> Steps { get; }

    /// <exception cref="InvalidOperationException">The expression is not a path of properties, or it does not lead to
    /// <paramref name="targetType"/>.</exception>
    public static NavigationPath Parse(LambdaExpression navigation, Type targetType)
        => Cache.GetOrAdd($"{navigation.Parameters[0].Type.FullName}|{navigation}|{targetType.FullName}", static (_, args) =>
        {
            var (navigation, targetType) = args;
            var steps = new List<PropertyInfo>();
            Collect(navigation.Body, navigation.Parameters[0], steps, navigation);

            if (steps.Count == 0 || !targetType.IsAssignableFrom(ElementType(steps[^1].PropertyType)))
                throw NotAPath(navigation);

            return new NavigationPath(navigation, steps);
        }, (navigation, targetType));

    /// <summary>
    /// The related objects the rows hold at the end of the path: collections are flattened, nulls skipped.
    /// </summary>
    public IReadOnlyList<object> Follow<TEntity>(IReadOnlyList<TEntity> rows) where TEntity : class
    {
        IReadOnlyList<object> current = rows;
        foreach (var step in Steps)
        {
            var next = new List<object>();
            var isCollection = IsCollection(step.PropertyType);

            foreach (var item in current)
            {
                var value = step.GetValue(item);
                if (value is null)
                    continue;

                if (isCollection)
                {
                    foreach (var element in (IEnumerable)value)
                    {
                        if (element is not null)
                            next.Add(element);
                    }
                }
                else
                {
                    next.Add(value);
                }
            }

            current = next;
        }

        return current;
    }

    /// <summary>
    /// Throws unless every navigation on the path is loaded by the query: included (<c>Include</c>, then
    /// <c>ThenInclude</c> for each further step), owned or auto-included. Properties that are not navigations of the
    /// model (complex properties, unmapped ones) are not checked.
    /// </summary>
    public void EnsureLoaded(IReadOnlyList<IncludeInfo> includes, IModel model, ExtensionInfo extension)
    {
        IEnumerable<IncludeInfo> level = includes;
        var type = _expression.Parameters[0].Type;
        var path = new List<string>();

        foreach (var step in Steps)
        {
            path.Add(step.Name);
            var matches = level.Where(include => IncludedProperty(include.Expression) == step.Name).ToList();

            if (matches.Count == 0)
            {
                var entityType = model.FindEntityType(type);
                var navigation = (INavigationBase?)entityType?.FindNavigation(step.Name) ?? entityType?.FindSkipNavigation(step.Name);

                if (navigation is not null && !navigation.IsEagerLoaded)
                {
                    throw new InvalidOperationException(
                        $".Extension({_expression}, {extension.Property}) reads {string.Join(".", path)}, which the query does "
                        + $"not load: include it first, for example .Include(x => x.{path[0]})"
                        + string.Concat(path.Skip(1).Select(name => $".ThenInclude(y => y.{name})"))
                        + ".");
                }
            }

            level = matches.SelectMany(include => include.ThenIncludes);
            type = ElementType(step.PropertyType);
        }
    }

    private static void Collect(Expression expression, ParameterExpression parameter, List<PropertyInfo> steps, LambdaExpression whole)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.TypeAs } unary)
            expression = unary.Operand;

        switch (expression)
        {
            case ParameterExpression root when root == parameter:
                return;

            case MemberExpression { Member: PropertyInfo property, Expression: { } owner }:
                Collect(owner, parameter, steps, whole);
                steps.Add(property);
                return;

            case MethodCallExpression { Method.Name: nameof(Enumerable.Select) or nameof(Enumerable.SelectMany), Arguments: [var source, var selectorArgument] } call
                when call.Method.DeclaringType == typeof(Enumerable)
                     && Unquote(selectorArgument) is LambdaExpression { Parameters.Count: 1 } selector:
                Collect(source, parameter, steps, whole);
                Collect(selector.Body, selector.Parameters[0], steps, whole);
                return;

            default:
                throw NotAPath(whole);
        }
    }

    private static Expression Unquote(Expression expression)
        => expression is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : expression;

    /// <summary>
    /// The property an include selects: <c>x =&gt; x.Teams</c>, also filtered (<c>x =&gt; x.Teams.Where(...)</c>).
    /// </summary>
    private static string? IncludedProperty(LambdaExpression include)
    {
        var expression = include.Body;
        while (true)
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.TypeAs } unary)
                expression = unary.Operand;

            switch (expression)
            {
                case MemberExpression { Member: PropertyInfo property } member when member.Expression == include.Parameters[0]:
                    return property.Name;
                case MethodCallExpression { Object: null, Arguments.Count: > 0 } call:
                    expression = call.Arguments[0];
                    continue;
                default:
                    return null;
            }
        }
    }

    private static bool IsCollection(Type type)
        => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

    private static Type ElementType(Type type)
    {
        if (!IsCollection(type))
            return type;

        if (type.IsArray)
            return type.GetElementType()!;

        var enumerable = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            ? type
            : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));

        return enumerable?.GetGenericArguments()[0] ?? typeof(object);
    }

    private static InvalidOperationException NotAPath(LambdaExpression navigation)
        => new($".Extension({navigation}, ...) must select a navigation as a path of properties, for example "
               + "x => x.Team, x => x.Post.Blog, x => x.Teams or x => x.Teams.SelectMany(t => t.Members).");
}
