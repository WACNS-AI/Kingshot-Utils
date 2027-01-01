using Kingshot_Utils.Features;

namespace Kingshot_Utils.Tests.Features;

public class SiteNavigationTests
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    [Fact]
    public void Five_tabs_by_job_in_order()
    {
        var tabs = SiteNavigation.Build(None, isOwner: false, signedIn: true);

        Assert.Equal(["home", "codes", "alliance", "scout", "kvk"], tabs.Select(t => t.Id));
        Assert.Equal(["/", "/gift-codes", "/alliance", "/intel", "/kvk"], tabs.Select(t => t.Href));
    }

    [Fact]
    public void Item_keys_and_order_follow_the_menu_tree()
    {
        var tabs = SiteNavigation.Build(None, isOwner: false, signedIn: true).ToDictionary(t => t.Id);

        Assert.Equal(["home.command", "home.schedule", "home.advisor"], tabs["home"].Links.Select(l => l.Key));
        Assert.Equal(["codes.list"], tabs["codes"].Links.Select(l => l.Key));
        Assert.Equal(["alliance.mine", "alliance.activity", "alliance.signups", "alliance.bear"], tabs["alliance"].Links.Select(l => l.Key));
        Assert.Equal(["scout.search", "scout.kingdoms", "scout.compare", "scout.targets"], tabs["scout"].Links.Select(l => l.Key));
        Assert.Equal(["kvk.warroom", "kvk.opponent", "kvk.pairings"], tabs["kvk"].Links.Select(l => l.Key));
    }

    [Fact]
    public void Codes_is_a_single_item_so_a_direct_link()
    {
        Assert.Single(SiteNavigation.Build(None).Single(t => t.Id == "codes").Links);
    }

    [Fact]
    public void Kvk_stays_latin_the_other_labels_do_not()
    {
        var tabs = SiteNavigation.Build(None);

        Assert.True(tabs.Single(t => t.Id == "kvk").KeepLatin);
        Assert.All(tabs.Where(t => t.Id != "kvk"), t => Assert.False(t.KeepLatin));
    }

    [Fact]
    public void The_advisor_is_for_signed_in_visitors_only()
    {
        var anon = SiteNavigation.Build(None, signedIn: false).Single(t => t.Id == "home");

        Assert.DoesNotContain(anon.Links, l => l.Key == "home.advisor");
    }

    [Fact]
    public void A_hidden_item_leaves_its_tab_and_a_tab_with_none_left_is_dropped()
    {
        var tabs = SiteNavigation.Build(new HashSet<string> { "codes.list", "kvk.pairings", "kvk.opponent" });

        Assert.DoesNotContain(tabs, t => t.Id == "codes");
        var kvk = tabs.Single(t => t.Id == "kvk");
        Assert.Single(kvk.Links);
        Assert.Equal("/kvk", kvk.Href);
    }

    [Fact]
    public void A_tab_points_at_its_first_visible_page()
    {
        var alliance = SiteNavigation.Build(new HashSet<string> { "alliance.mine", "alliance.activity" }).Single(t => t.Id == "alliance");

        Assert.Equal("/sign-ups", alliance.Href);
    }

    [Fact]
    public void The_owner_does_not_add_a_tab_item_admin_is_in_the_me_menu()
    {
        Assert.Equal(
            SiteNavigation.Build(None, isOwner: false).SelectMany(t => t.Links).Select(l => l.Key),
            SiteNavigation.Build(None, isOwner: true).SelectMany(t => t.Links).Select(l => l.Key)
        );
    }

    [Fact]
    public void Me_menu_signed_out_has_appearance_whats_new_and_privacy_only()
    {
        Assert.Equal(["me.appearance", "me.changelog", "me.privacy"], SiteNavigation.MeMenu(signedIn: false, isOwner: false).Select(m => m.Key));
    }

    [Fact]
    public void Me_menu_signed_in_adds_account_and_the_owner_adds_admin()
    {
        Assert.Equal(["me.account", "me.signups", "me.notifications", "me.appearance", "me.changelog", "me.privacy"], SiteNavigation.MeMenu(true, false).Select(m => m.Key));
        Assert.Equal(["me.account", "me.signups", "me.notifications", "me.appearance", "me.changelog", "me.privacy", "me.admin"], SiteNavigation.MeMenu(true, true).Select(m => m.Key));
        Assert.Equal(["me.appearance", "me.changelog", "me.privacy", "me.admin"], SiteNavigation.MeMenu(false, true).Select(m => m.Key));
    }

    [Theory]
    [InlineData("/", "home", "home.command")]
    [InlineData("/events", "home", "home.schedule")]
    [InlineData("/events/2585", "home", "home.schedule")]
    [InlineData("/events/go", "home", "home.schedule")]
    [InlineData("/advisor", "home", "home.advisor")]
    [InlineData("/gift-codes", "codes", "codes.list")]
    [InlineData("/gift-codes/ABC123", "codes", "codes.list")]
    [InlineData("/claims/run/5", "codes", "codes.list")]
    [InlineData("/alliance", "alliance", "alliance.mine")]
    [InlineData("/history/quiet", "alliance", "alliance.activity")]
    [InlineData("/sign-ups", "alliance", "alliance.signups")]
    [InlineData("/sign-ups/abc", "alliance", "alliance.signups")]
    [InlineData("/bear-hunt/2585", "alliance", "alliance.bear")]
    [InlineData("/intel", "scout", "scout.search")]
    [InlineData("/intel/compare", "scout", "scout.compare")]
    [InlineData("/scout", "scout", "scout.search")]
    [InlineData("/players", "scout", "scout.search")]
    [InlineData("/players/12345", "scout", "scout.search")]
    [InlineData("/players/compare", "scout", "scout.compare")]
    [InlineData("/alliances", "scout", "scout.search")]
    [InlineData("/alliances/compare", "scout", "scout.compare")]
    [InlineData("/kingdoms", "scout", "scout.kingdoms")]
    [InlineData("/transfers/2026-11", "scout", "scout.kingdoms")]
    [InlineData("/kingdoms/240", "scout", "scout.kingdoms")]
    [InlineData("/kingdoms/240/boards/personal_power", "scout", "scout.kingdoms")]
    [InlineData("/watchlist", "scout", "scout.targets")]
    [InlineData("/watchlist/featured", "scout", "scout.targets")]
    [InlineData("/intel/targets", "scout", "scout.targets")]
    [InlineData("/kvk", "kvk", "kvk.warroom")]
    [InlineData("/kvk/2585", "kvk", "kvk.warroom")]
    [InlineData("/kvk/matchups", "kvk", "kvk.pairings")]
    [InlineData("/kvk/2585/opponent", "kvk", "kvk.opponent")]
    [InlineData("/kvk/2585/prep", "kvk", "kvk.prep")]
    public void Resolve_marks_the_tab_and_item_of_a_path(string path, string tab, string item)
    {
        var active = SiteNavigation.Resolve(path);

        Assert.Equal(new NavActive(tab, item), active);
    }

    [Theory]
    [InlineData("/account")]
    [InlineData("/account/claim")]
    [InlineData("/signin")]
    [InlineData("/appearance")]
    [InlineData("/privacy")]
    [InlineData("/plans")]
    [InlineData("/admin")]
    [InlineData("/eventsx")]
    [InlineData("/status/404")]
    public void Pages_in_no_tab_mark_nothing(string path) => Assert.Null(SiteNavigation.Resolve(path));

    [Fact]
    public void An_alliance_page_is_Alliance_when_it_is_mine_and_Scout_when_it_is_not()
    {
        Func<int, string, bool> mine = (kid, tag) => kid == 240 && tag.Equals("NAM", StringComparison.OrdinalIgnoreCase);

        Assert.Equal(new NavActive("alliance", "alliance.mine"), SiteNavigation.Resolve("/alliances/240/NAM", mine));
        Assert.Equal(new NavActive("alliance", "alliance.mine"), SiteNavigation.Resolve("/alliances/240/nam", mine));
        Assert.Equal(new NavActive("scout", "scout.search"), SiteNavigation.Resolve("/alliances/240/ABC", mine));
        Assert.Equal(new NavActive("scout", "scout.search"), SiteNavigation.Resolve("/alliances/241/NAM", mine));
        Assert.Equal(new NavActive("scout", "scout.search"), SiteNavigation.Resolve("/alliances/240/NAM", null));
    }

    [Fact]
    public void The_pick_panel_of_an_unresolved_Alliance_tab_marks_Alliance()
    {
        Assert.Equal(new NavActive("alliance", "alliance.mine"), SiteNavigation.Resolve("/intel", pickingAlliance: true));
        Assert.Equal(new NavActive("scout", "scout.search"), SiteNavigation.Resolve("/intel"));
    }

    [Fact]
    public void Every_menu_href_resolves_to_its_own_tab()
    {
        foreach (var tab in SiteNavigation.All)
        foreach (var link in tab.Links)
        {
            var active = SiteNavigation.Resolve(link.Href);
            Assert.True(active is not null && active.TabId == tab.Id, $"{link.Key} ({link.Href}) marks {active}");
        }
    }

    [Theory]
    [InlineData(Kingshot_Utils.Features.Entry.EntrySource.Personal, true)]
    [InlineData(Kingshot_Utils.Features.Entry.EntrySource.Linked, true)]
    [InlineData(Kingshot_Utils.Features.Entry.EntrySource.Remembered, false)]
    [InlineData(Kingshot_Utils.Features.Entry.EntrySource.Site, false)]
    public void Only_a_personal_or_linked_alliance_is_mine_for_the_Alliance_tab(Kingshot_Utils.Features.Entry.EntrySource source, bool expected)
    {
        var entry = new Kingshot_Utils.Features.Entry.EntryAlliance(240, "NAM", source);
        Assert.Equal(expected, SiteNavigation.IsMyAlliance(entry, 240, "nam"));
        Assert.False(SiteNavigation.IsMyAlliance(entry, 241, "NAM"));
        Assert.False(SiteNavigation.IsMyAlliance(null, 240, "NAM"));
    }
}
