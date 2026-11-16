using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Tests.Admin;

public class AdminNavigationTests
{
    [Fact]
    public void Every_owner_page_appears_once()
    {
        var ids = AdminNavigation.Categories.SelectMany(c => c.Sections).Select(s => s.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(24, ids.Count);
    }

    [Theory]
    [InlineData("crawler", "data")]
    [InlineData("settings", "site")]
    [InlineData("plans", "people")]
    [InlineData("claims", "people")]
    [InlineData("bearhunt", "tools")]
    [InlineData("logs", "safety")]
    public void A_page_opens_its_own_area(string section, string category) =>
        Assert.Equal(category, AdminNavigation.CategoryOf(section).Id);

    [Fact]
    public void Unknown_page_falls_back_to_the_first_area() => Assert.Equal("site", AdminNavigation.CategoryOf("nope").Id);

    [Fact]
    public async Task Owner_page_shows_its_area_and_page_name()
    {
        using var factory = new Kingshot_Utils.Tests.Infrastructure.SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);
        var html = await (await owner.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-cat=\"data\" aria-current=true", html);
        Assert.Contains("href=\"/admin/crawler\" aria-current=page", html);
        Assert.DoesNotContain("data-admin-cat=\"site\" aria-current", html);
    }
}
