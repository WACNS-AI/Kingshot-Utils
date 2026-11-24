using Kingshot_Utils.Features;

namespace Kingshot_Utils.Tests.Features;

public class SiteNavigationTests
{
    private static IReadOnlySet<string> None => new HashSet<string>();

    [Fact]
    public void Five_tabs_in_order_when_nothing_is_hidden()
    {
        var tabs = SiteNavigation.Build(None, isOwner: false);

        Assert.Equal(["home", "scout", "kvk", "events", "more"], tabs.Select(t => t.Id).ToArray());
    }

    [Fact]
    public void Tabs_have_their_fixed_addresses_and_icons()
    {
        var tabs = SiteNavigation.Build(None, isOwner: false);
        var byId = tabs.ToDictionary(t => t.Id);

        Assert.Equal("/", byId["home"].Href);
        Assert.Equal("/scout", byId["scout"].Href);
        Assert.Equal("/kvk", byId["kvk"].Href);
        Assert.Equal("/events", byId["events"].Href);
        Assert.Equal(["home", "scout", "kvk", "events", "more"], tabs.Select(t => t.IconId).ToArray());
    }

    [Fact]
    public void Scout_links_players_alliances_and_kingdoms_in_that_order()
    {
        var scout = SiteNavigation.Build(None, isOwner: false).Single(t => t.Id == "scout");

        Assert.Equal(["players", "alliances", "kingdoms"], scout.Links.Select(l => l.Section).ToArray());
        Assert.Equal("/scout", scout.Href);
    }

    [Fact]
    public void Scout_keeps_its_hub_address_when_sections_are_hidden()
    {
        var tabs = SiteNavigation.Build(new HashSet<string> { "players", "alliances" }, isOwner: false);
        var scout = tabs.Single(t => t.Id == "scout");

        Assert.Equal("/scout", scout.Href);
        Assert.Equal(["kingdoms"], scout.Links.Select(l => l.Section).ToArray());
    }

    [Fact]
    public void Scout_section_marks_the_scout_tab()
    {
        Assert.True(SiteNavigation.IsKnownSection("scout"));
        Assert.Equal("scout", SiteNavigation.TabFor("scout"));
    }

    [Fact]
    public void Hiding_all_scout_sections_removes_the_scout_tab()
    {
        var tabs = SiteNavigation.Build(new HashSet<string> { "players", "alliances", "kingdoms" }, isOwner: false);

        Assert.DoesNotContain(tabs, t => t.Id == "scout");
        Assert.Equal(["home", "kvk", "events", "more"], tabs.Select(t => t.Id).ToArray());
    }

    [Fact]
    public void Events_tab_holds_events_sign_ups_and_bear_hunt()
    {
        var events = SiteNavigation.Build(None, isOwner: false).Single(t => t.Id == "events");

        Assert.Equal(["events", "sign-ups", "bear-hunt"], events.Links.Select(l => l.Section).ToArray());
    }

    [Fact]
    public void More_holds_the_secondary_pages_and_history_links_to_quiet_members()
    {
        var more = SiteNavigation.Build(None, isOwner: false).Single(t => t.Id == "more");

        Assert.Equal(["gift-codes", "watchlist", "history", "plans", "privacy", "account"], more.Links.Select(l => l.Section).ToArray());
        Assert.Equal("/history/quiet", more.Links.Single(l => l.Section == "history").Href);
    }

    [Fact]
    public void Admin_link_appears_only_for_owners()
    {
        var anon = SiteNavigation.Build(None, isOwner: false).Single(t => t.Id == "more");
        var owner = SiteNavigation.Build(None, isOwner: true).Single(t => t.Id == "more");

        Assert.DoesNotContain(anon.Links, l => l.Section == "admin");
        var admin = Assert.Single(owner.Links, l => l.Section == "admin");
        Assert.Equal("/admin", admin.Href);
        Assert.Equal(owner.Links.Last(), admin);
    }

    [Theory]
    [InlineData("bear-hunt", "events")]
    [InlineData("sign-ups", "events")]
    [InlineData("gift-codes", "more")]
    [InlineData("history", "more")]
    [InlineData("admin", "more")]
    [InlineData("kingdoms", "scout")]
    [InlineData("kvk", "kvk")]
    [InlineData("", "home")]
    [InlineData("nope", "home")]
    public void TabFor_maps_a_section_to_its_tab(string section, string tab) => Assert.Equal(tab, SiteNavigation.TabFor(section));
}
