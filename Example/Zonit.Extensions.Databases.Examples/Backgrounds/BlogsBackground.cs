using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Zonit.Extensions.Databases.Examples.Dto;
using Zonit.Extensions.Databases.Examples.Repositories;

namespace Zonit.Extensions.Databases.Examples.Backgrounds;

internal class BlogsBackground(
    IBlogRepository _blogsRepository,
    ILogger<BlogsBackground> _logger
    ) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(2000, stoppingToken);

        // Update range
        var count = await _blogsRepository.Where(x => x.Created > DateTime.Now.AddYears(-1)).UpdateRangeAsync(x =>
        {
            x.Title = "New all title";
            x.Content = "New all content";
        }, stoppingToken);

        if (count is not null)
            _logger.LogInformation("Updated {Count} blogs", count);

        // Note: DTO mapping requires IMappingService registration
        // For production, register a mapping service (e.g., AutoMapper adapter)
        // Read with Extension
        var blogs = await _blogsRepository
            .AsQuery()
            .Extension(x => x.User)
            .ToListAsync(stoppingToken);

        // ToListAsync never returns null: no rows is an empty list.
        if (blogs.Count == 0)
            _logger.LogInformation("Blogs not found");

        foreach (var blog in blogs)
        {
            _logger.LogInformation("Blog: {User} {Id} {Title} {Content} {Created}", blog.User, blog.Id, blog.Title, blog.Content, blog.Created);
        }

        // Read first
        var blogFirst = await _blogsRepository
            .OrderBy(x => x.Id)
            .GetFirstAsync(stoppingToken);

        if (blogFirst is not null)
            _logger.LogInformation("First blog: {Id} {Title} {Content} {Created}", blogFirst.Id, blogFirst.Title, blogFirst.Content, blogFirst.Created);
        else
            _logger.LogInformation("Blog not found");

    }
}