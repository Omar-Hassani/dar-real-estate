using Microsoft.EntityFrameworkCore;

namespace RealEstate.Application.Common.Pagination;

public class PaginationParams
{
    public const int MaxPageSize = 50;
    private int _page = 1;
    private int _pageSize = 20;

    /// <summary>1-based page number.</summary>
    public int Page { get => _page; set => _page = value < 1 ? 1 : value; }

    /// <summary>Items per page (1-50).</summary>
    public int PageSize { get => _pageSize; set => _pageSize = Math.Clamp(value, 1, MaxPageSize); }

    public int Skip => (Page - 1) * PageSize;
}

public sealed class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;

    public static PagedResult<T> Empty(PaginationParams p) => new() { Page = p.Page, PageSize = p.PageSize };

    public PagedResult<TOut> Map<TOut>(Func<T, TOut> map) => new()
    {
        Items = Items.Select(map).ToList(), Page = Page, PageSize = PageSize, TotalCount = TotalCount
    };
}

public static class PagingExtensions
{
    /// <summary>COUNT + OFFSET/FETCH. The query must already be ordered.</summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(this IQueryable<T> query, PaginationParams p, CancellationToken ct)
    {
        var total = await query.CountAsync(ct);
        if (total == 0) return PagedResult<T>.Empty(p);

        var items = await query.Skip(p.Skip).Take(p.PageSize).ToListAsync(ct);
        return new PagedResult<T> { Items = items, Page = p.Page, PageSize = p.PageSize, TotalCount = total };
    }
}
