namespace Zonit.Extensions.Databases;

/// <summary>
/// One page of an ordered query: its rows and where it sits among the pages (<c>ToPageAsync</c>,
/// <c>ToLastPageAsync</c>).
/// </summary>
/// <remarks>
/// Pages are numbered from the start of the ordering: page 1 holds its first <see cref="Size"/> rows, and only the last
/// page can be shorter. Ordered oldest first, page 1 holds the oldest rows and the last page the newest, so rows added
/// later only change the last page and add pages after it.
/// </remarks>
/// <typeparam name="T">The row type.</typeparam>
public sealed class Page<T>
{
    /// <summary>
    /// Creates a page, for example to return the rows of a page mapped to another type.
    /// </summary>
    /// <param name="items">The rows of the page, at most <paramref name="size"/>.</param>
    /// <param name="number">The 1-based page number.</param>
    /// <param name="size">The page size: the most rows a page holds.</param>
    /// <param name="totalCount">The number of rows in all pages.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> or <paramref name="size"/> is less than
    /// 1, <paramref name="totalCount"/> is negative, or <paramref name="items"/> holds more than
    /// <paramref name="size"/> rows.</exception>
    public Page(IReadOnlyList<T> items, int number, int size, int totalCount)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentOutOfRangeException.ThrowIfLessThan(number, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCount);
        if (items.Count > size)
            throw new ArgumentOutOfRangeException(nameof(items), items.Count, $"A page of size {size} cannot hold {items.Count} rows.");

        Items = items;
        Number = number;
        Size = size;
        TotalCount = totalCount;
        PageCount = (int)((totalCount + (long)size - 1) / size);
    }

    /// <summary>
    /// The rows of the page, in the query's order. Never <see langword="null"/>; empty past the last page.
    /// </summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>
    /// The 1-based page number.
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// The page size: the most rows a page holds.
    /// </summary>
    public int Size { get; }

    /// <summary>
    /// The number of rows in all pages.
    /// </summary>
    public int TotalCount { get; }

    /// <summary>
    /// The number of pages; 0 when there are no rows.
    /// </summary>
    public int PageCount { get; }

    /// <summary>
    /// Whether there is a page before this one.
    /// </summary>
    public bool HasPrevious => Number > 1;

    /// <summary>
    /// Whether there is a page after this one.
    /// </summary>
    public bool HasNext => Number < PageCount;
}
