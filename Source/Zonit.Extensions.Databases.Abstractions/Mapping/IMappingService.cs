namespace Zonit.Extensions.Databases;

/// <summary>
/// Maps entities to DTOs for the <c>TDto</c> overloads (<c>ToListAsync&lt;TDto&gt;</c>, <c>GetByIdAsync&lt;TDto&gt;</c>,
/// <c>FirstOrDefaultAsync&lt;TDto&gt;</c>, <c>ToPageAsync&lt;TDto&gt;</c>, <c>AddAsync&lt;TDto&gt;</c>).
/// </summary>
/// <remarks>
/// Register one in the service provider the repository is built from
/// (<c>services.AddSingleton&lt;IMappingService, MyMappingService&gt;()</c>). Without one, a DTO type must be the entity
/// type or a type it derives from; anything else throws <see cref="InvalidOperationException"/>. A projection with a
/// selector (<c>Select(x =&gt; new Dto(...))</c>) needs no mapping service.
/// </remarks>
public interface IMappingService
{
    /// <summary>
    /// Maps an entity to a DTO.
    /// </summary>
    /// <typeparam name="TDto">The target DTO type.</typeparam>
    /// <param name="entity">The source entity.</param>
    /// <returns>The mapped DTO or null if entity is null.</returns>
    TDto? Map<TDto>(object? entity);

    /// <summary>
    /// Maps a list of entities to DTOs.
    /// </summary>
    /// <typeparam name="TDto">The target DTO type.</typeparam>
    /// <param name="entities">The source entities.</param>
    /// <returns>The mapped DTOs, in the order of <paramref name="entities"/>; empty for no entities, never null.</returns>
    IReadOnlyList<TDto> MapList<TDto>(IEnumerable<object> entities);
}
