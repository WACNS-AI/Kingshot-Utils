using Kingshot_Utils.Paging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Tests.Paging;

public class PagerVmTests
{
    private static IQueryCollection Query(string raw) => new QueryCollection(QueryHelpers.ParseQuery(raw));

    [Fact]
    public void Window_at_the_start_has_no_leading_gap()
    {
        var vm = new PagerVm(1, 13, 312);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, vm.Window.ToArray());
        Assert.False(vm.ShowFirst);
        Assert.True(vm.ShowLast);
    }

    [Fact]
    public void Window_in_the_middle_has_both_gaps()
    {
        var vm = new PagerVm(7, 13, 312);
        Assert.Equal(new[] { 5, 6, 7, 8, 9 }, vm.Window.ToArray());
        Assert.True(vm.ShowFirst);
        Assert.True(vm.ShowLast);
    }

    [Fact]
    public void Window_at_the_end_has_no_trailing_gap()
    {
        var vm = new PagerVm(13, 13, 312);
        Assert.Equal(new[] { 9, 10, 11, 12, 13 }, vm.Window.ToArray());
        Assert.True(vm.ShowFirst);
        Assert.False(vm.ShowLast);
    }

    [Fact]
    public void Short_pager_shows_every_page_without_gaps()
    {
        var vm = new PagerVm(2, 3, 70);
        Assert.Equal(new[] { 1, 2, 3 }, vm.Window.ToArray());
        Assert.False(vm.ShowFirst);
        Assert.False(vm.ShowLast);
    }

    [Fact]
    public void A_single_page_is_not_visible()
    {
        Assert.False(new PagerVm(1, 1, 10).Visible);
        Assert.True(new PagerVm(1, 2, 30).Visible);
    }

    [Fact]
    public void Rows_come_from_the_page_size()
    {
        var paged = new Paged<int>(Enumerable.Range(0, 25).ToList(), 2, 25, 312);
        var vm = PagerVm.For(paged, "p");
        Assert.Equal("p", vm.Param);
        Assert.Equal(26, vm.FirstRow);
        Assert.Equal(50, vm.LastRow);
        Assert.Equal(25, vm.Size);
    }

    [Fact]
    public void Last_page_rows_stop_at_the_total()
    {
        var vm = new PagerVm(13, 13, 302, Size: 25);
        Assert.Equal(301, vm.FirstRow);
        Assert.Equal(302, vm.LastRow);
    }

    [Fact]
    public void Without_a_size_there_are_no_rows()
    {
        var vm = new PagerVm(2, 13, 312);
        Assert.Equal(0, vm.FirstRow);
        Assert.Equal(0, vm.LastRow);
    }

    [Fact]
    public void Href_keeps_other_parameters_and_puts_the_page_last()
    {
        Assert.Equal("/x?a=1&a=2&p=5", PagerVm.Href("/x", Query("a=1&p=4&a=2"), "p", 5));
    }

    [Fact]
    public void Href_for_page_one_drops_the_parameter()
    {
        Assert.Equal("/x?a=1&a=2", PagerVm.Href("/x", Query("a=1&p=4&a=2"), "p", 1));
        Assert.Equal("/x", PagerVm.Href("/x", Query(""), "p", 1));
        Assert.Equal("/x", PagerVm.Href("/x", Query(""), "p", 0));
    }

    [Fact]
    public void Href_escapes_values()
    {
        Assert.Equal("/x?q=a%20b%26c&p=2", PagerVm.Href("/x", Query("q=a+b%26c"), "p", 2));
    }
}
