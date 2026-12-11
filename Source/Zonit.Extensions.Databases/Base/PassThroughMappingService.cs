namespace Zonit.Extensions.Databases;

/// <summary>
/// The mapping service of a repository whose service provider has none: returns an entity as a DTO when the DTO type is
/// the entity type or one of its base types, and throws otherwise.
/// </summary>
internal sealed class PassThroughMappingService : IMappingService
{
    /// <summary>
    /// Singleton instance.
    /// </summary>
    public static IMappingService Instance { get; } = new PassThroughMappingService();

    /// <inheritdoc />
    public TDto? Map<TDto>(object? entity)
    {
        if (entity is null)
            return default;

        if (entity is TDto dto)
            return dto;

        throw new InvalidOperationException(
            $"Cannot map {entity.GetType().Name} to {typeof(TDto).Name}. " +
            "Register an IMappingService implementation for DTO mapping.");
    }

    /// <inheritdoc />
    public IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities)
    {
        if (entities is IReadOnlyList<TDto> dtoList)
            return dtoList;

        if (entities is IEnumerable<TDto> dtoEnumerable)
            return dtoEnumerable.ToList();

        throw new InvalidOperationException(
            $"Cannot map entities to {typeof(TDto).Name}. " +
            "Register an IMappingService implementation for DTO mapping.");
    }
}
