using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Tests.Paging;

public class PagedTests
{
    [Fact]
    public void From_clamps()
    {
        Assert.Equal(new PageRequest(1, 25), PageRequest.From(null, 25));
        Assert.Equal(1, PageRequest.From(0, 25).Page);
        Assert.Equal(1, PageRequest.From(-4, 25).Page);
        Assert.Equal(PageRequest.MaxPage, PageRequest.From(int.MaxValue, 25).Page);
        Assert.Equal(1, PageRequest.From(1, 0).Size);
        Assert.Equal(100, PageRequest.From(1, 5000).Size);
    }

    [Fact]
    public void Offset_is_zero_based()
    {
        Assert.Equal(0, new PageRequest(1, 25).Offset);
        Assert.Equal(50, new PageRequest(3, 25).Offset);
    }

    [Fact]
    public void ClampTo_pulls_a_stale_page_back()
    {
        Assert.Equal(4, new PageRequest(9, 25).ClampTo(100).Page);
        Assert.Equal(1, new PageRequest(9, 25).ClampTo(0).Page);
        Assert.Equal(2, new PageRequest(2, 25).ClampTo(26).Page);
    }

    [Fact]
    public void Paged_math()
    {
        var p = new Paged<int>(Enumerable.Range(0, 25).ToList(), 2, 25, 312);
        Assert.Equal(13, p.Pages);
        Assert.True(p.HasPrev);
        Assert.True(p.HasNext);
        Assert.False(p.IsEmpty);
        Assert.Equal(26, p.FirstRow);
        Assert.Equal(50, p.LastRow);

        var last = new Paged<int>(new[] { 1, 2 }, 13, 25, 302);
        Assert.False(last.HasNext);
        Assert.Equal(301, last.FirstRow);
        Assert.Equal(302, last.LastRow);

        var empty = new Paged<int>(Array.Empty<int>(), 1, 25, 0);
        Assert.True(empty.IsEmpty);
        Assert.Equal(1, empty.Pages);
        Assert.Equal(0, empty.FirstRow);
        Assert.Equal(0, empty.LastRow);
        Assert.False(empty.HasPrev);
        Assert.False(empty.HasNext);
    }
}
