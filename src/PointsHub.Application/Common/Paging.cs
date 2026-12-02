using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Common;

public interface IPagedQuery
{
    int? Page { get; }

    int? PageSize { get; }
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < TotalPages;
}

public static class Paged
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 100_000;

    public static int PageNumber(this IPagedQuery query) => query.Page ?? 1;

    public static int Size(this IPagedQuery query) => query.PageSize ?? DefaultPageSize;

    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> source,
        IPagedQuery query,
        CancellationToken cancellationToken)
    {
        var page = query.PageNumber();
        var size = query.Size();
        var total = await source.CountAsync(cancellationToken);
        var items = await source.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, page, size, total);
    }

    public static async Task<PagedResult<TResult>> ToPagedResultAsync<TSource, TResult>(
        this IQueryable<TSource> source,
        IPagedQuery query,
        Func<TSource, TResult> map,
        CancellationToken cancellationToken)
    {
        var page = await source.ToPagedResultAsync(query, cancellationToken);
        return new PagedResult<TResult>(page.Items.Select(map).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public static PagedResult<T> ToPagedResult<T>(this IReadOnlyList<T> source, IPagedQuery query)
    {
        var page = query.PageNumber();
        var size = query.Size();
        var items = source.Skip((page - 1) * size).Take(size).ToList();
        return new PagedResult<T>(items, page, size, source.Count);
    }
}
