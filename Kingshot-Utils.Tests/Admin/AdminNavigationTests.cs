using System.Xml.Linq;
using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Tests.Admin;

public class AdminNavigationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string ResxPath(string file) => Path.Combine(RepoRoot(), "Kingshot-Utils", "Resources", file);

    [Fact]
    public void Every_owner_page_appears_once()
    {
        var ids = AdminNavigation.Categories.SelectMany(c => c.Sections).Select(s => s.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(48, ids.Count); // the kingdom feeds, the feedback votes and notes, the feature-use counts, the switch-on ledger, S8-a's 31, the quota planner, all settings, eligibility, the schedule mapping, targets and feeds, the five notification pages (Web push: S6-4), the changelog, the game-data tables and languages
    }

    [Theory]
    [InlineData("overview", "overview")]
    [InlineData("status", "monitoring")]
    [InlineData("traffic", "monitoring")]
    [InlineData("audit", "monitoring")]
    [InlineData("errors", "monitoring")]
    [InlineData("allianceaccents", "community")]
    [InlineData("style", "site")]
    [InlineData("eventtypes", "community")]
    [InlineData("bearhunt", "community")]
    [InlineData("schedulemapping", "community")]
    [InlineData("targetsfeeds", "community")]
    [InlineData("giftredeem", "giftcodes")]
    [InlineData("claims", "members")]
    [InlineData("plans", "members")]
    [InlineData("removals", "members")]
    [InlineData("crawler", "datasources")]
    [InlineData("kingdomfeeds", "datasources")]
    [InlineData("history", "datasources")]
    [InlineData("settings", "site")]
    [InlineData("controls", "site")]
    [InlineData("sitelog", "monitoring")]
    [InlineData("logs", "monitoring")]
    public void A_page_opens_its_own_area(string section, string category) =>
        Assert.Equal(category, AdminNavigation.CategoryOf(section).Id);

    [Fact]
    public void Unknown_page_falls_back_to_the_first_area() => Assert.Equal("overview", AdminNavigation.CategoryOf("nope").Id);

    [Fact]
    public void No_page_still_points_at_a_tab_url()
    {
        foreach (var section in AdminNavigation.Categories.SelectMany(c => c.Sections))
            Assert.DoesNotContain("?tab=", section.Href);
    }

    [Fact]
    public void Every_label_has_english_and_arabic_text()
    {
        var keys = AdminNavigation.Categories
            .SelectMany(c => new[] { c.LabelKey }.Concat(c.Sections.Select(s => s.LabelKey)))
            .Distinct()
            .ToList();

        foreach (var file in new[] { "SharedResource.resx", "SharedResource.ar.resx" })
        {
            var doc = XDocument.Load(ResxPath(file));
            var values = doc.Descendants("data")
                .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");
            foreach (var key in keys)
            {
                Assert.True(values.TryGetValue(key, out var value), $"{file} has no entry for {key}");
                Assert.False(string.IsNullOrWhiteSpace(value), $"{file} has a blank value for {key}");
            }
        }
    }

    [Fact]
    public async Task Owner_page_shows_its_area_and_page_name()
    {
        using var factory = new Kingshot_Utils.Tests.Infrastructure.SiteFactory();
        var owner = await AdminSession.SignedInAsync(factory);
        var html = await (await owner.GetAsync("/admin/crawler")).Content.ReadAsStringAsync();
        Assert.Matches("<details class=\"k-adm-cat\" data-admin-cat=\"datasources\" open", html);
        Assert.Matches("href=\"/admin/crawler\"[^>]*aria-current=\"page\"", html);
        Assert.DoesNotMatch("<details class=\"k-adm-cat\" data-admin-cat=\"overview\" open", html);
    }
}
