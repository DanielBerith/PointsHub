using PointsHub.Application.Common;

namespace PointsHub.UnitTests.Application;

public class PagingAndSearchTests
{
    private sealed record Query(int? Page, int? PageSize) : IPagedQuery;

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(1, 10, 1)]
    [InlineData(10, 10, 1)]
    [InlineData(11, 10, 2)]
    [InlineData(100, 20, 5)]
    public void Total_pages_rounds_up(int total, int pageSize, int expected)
    {
        Assert.Equal(expected, new PagedResult<int>([], 1, pageSize, total).TotalPages);
    }

    [Fact]
    public void Next_and_previous_flags_follow_the_page()
    {
        var first = new PagedResult<int>([], 1, 10, 25);
        var last = new PagedResult<int>([], 3, 10, 25);

        Assert.False(first.HasPreviousPage);
        Assert.True(first.HasNextPage);
        Assert.True(last.HasPreviousPage);
        Assert.False(last.HasNextPage);
    }

    [Fact]
    public void In_memory_paging_uses_defaults()
    {
        var items = Enumerable.Range(1, 45).ToList();

        var page = items.ToPagedResult(new Query(null, null));

        Assert.Equal(1, page.Page);
        Assert.Equal(Paged.DefaultPageSize, page.PageSize);
        Assert.Equal(Enumerable.Range(1, 20), page.Items);
        Assert.Equal(45, page.TotalCount);
    }

    [Fact]
    public void In_memory_paging_returns_the_requested_slice()
    {
        var page = Enumerable.Range(1, 45).ToList().ToPagedResult(new Query(3, 20));

        Assert.Equal(Enumerable.Range(41, 5), page.Items);
    }

    [Fact]
    public void Page_after_the_end_is_empty_but_keeps_the_total()
    {
        var page = Enumerable.Range(1, 5).ToList().ToPagedResult(new Query(4, 2));

        Assert.Empty(page.Items);
        Assert.Equal(5, page.TotalCount);
        Assert.Equal(3, page.TotalPages);
    }

    [Fact]
    public void Search_pattern_escapes_like_wildcards()
    {
        Assert.Equal("100\\%", SearchPattern.Escape("100%"));
        Assert.Equal("a\\_b", SearchPattern.Escape("a_b"));
        Assert.Equal("c\\\\d", SearchPattern.Escape("c\\d"));
    }

    [Fact]
    public void Contains_pattern_trims_and_wraps_in_wildcards()
    {
        Assert.Equal("%lunch%", SearchPattern.Contains("  lunch "));
        Assert.Equal("%50\\%%", SearchPattern.Contains("50%"));
    }

    [Fact]
    public void Exact_pattern_has_no_wildcards()
    {
        Assert.Equal("Department A", SearchPattern.Exact(" Department A "));
    }
}
