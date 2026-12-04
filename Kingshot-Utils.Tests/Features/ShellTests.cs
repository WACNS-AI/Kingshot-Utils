using System.Text.RegularExpressions;
using Kingshot_Utils.Access;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The shell every page shares: the five destinations, the More sheet, the kingdom chip and the Arabic layout.</summary>
public class ShellTests
{
    private const string ArabicCookie = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";
    private static readonly string[] TabIds = ["home", "scout", "kvk", "events", "more"];

    private static async Task<string> Page(HttpClient client, string path, bool arabic = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (arabic)
            req.Headers.Add("Cookie", ArabicCookie);
        using var res = await client.SendAsync(req);
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>The opening tag of the bottom-bar tab (or its desktop twin) for one destination.</summary>
    private static string TabTag(string html, string id) =>
        Regex.Match(html, $"<(?:a|summary|button) class=\"tab\"[^>]*data-tab=\"{id}\"[^>]*>").Value;

    private static string TopNav(string html)
    {
        var start = html.IndexOf("<nav class=\"topnav\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no desktop nav");
        return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
    }

    private static string TabBar(string html)
    {
        var start = html.IndexOf("<nav class=\"tabbar\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no bottom bar");
        return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Bottom_bar_has_exactly_five_tabs_in_order()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/");

        Assert.Equal(5, Regex.Matches(html, "class=\"tab\"").Count);
        var ids = Regex.Matches(html, "<(?:a|summary) class=\"tab\"[^>]*data-tab=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(TabIds, ids);
    }

    [Fact]
    public async Task Events_page_marks_the_events_tab_as_current()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.Contains("aria-current=\"page\"", TabTag(html, "events"));
        Assert.DoesNotContain("aria-current=\"page\"", TabTag(html, "home"));
    }

    [Fact]
    public async Task Home_tab_is_current_only_on_the_home_page()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient();

        Assert.Contains("aria-current=\"page\"", TabTag(await Page(client, "/"), "home"));
        Assert.DoesNotContain("aria-current=\"page\"", TabTag(await Page(client, "/privacy"), "home"));
    }

    [Fact]
    public async Task Unknown_page_marks_no_tab_as_current()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/no/such/page/here");

        foreach (var id in TabIds)
            Assert.DoesNotContain("aria-current=\"page\"", TabTag(html, id));
    }

    [Fact]
    public async Task Desktop_menu_has_the_same_five_tabs_with_the_others_in_dropdowns()
    {
        using var f = new SiteFactory();
        var nav = TopNav(await Page(f.CreateClient(), "/"));

        foreach (var id in TabIds)
            Assert.Contains($"data-tab=\"{id}\"", nav);
        Assert.Contains("data-nav=\"plans\"", nav); // More's links live in its dropdown
        Assert.Contains("data-nav=\"players\"", nav); // Scout's links live in its dropdown
    }

    [Fact]
    public async Task More_sheet_lists_more_links_and_signed_out_visitors_get_no_account_link()
    {
        using var f = new SiteFactory();
        var html = await Page(new UserSession(f).Client, "/");
        var sheet = TabBar(html);

        Assert.Contains("id=\"more-sheet\"", sheet);
        Assert.Contains("data-nav=\"plans\"", sheet);
        Assert.Contains("data-nav=\"privacy\"", sheet);
        Assert.DoesNotContain("data-nav=\"account\"", html);
    }

    [Fact]
    public async Task Signed_in_visitor_sees_the_account_link_in_the_more_sheet()
    {
        using var f = PersonalHomeTests.NewSite(new FakeMightPulseClient());
        var player = await PersonalHomeTests.PlayerAsync(f);

        var html = await (await player.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains("data-nav=\"account\"", TabBar(html));
    }

    [Fact]
    public async Task Hidden_gift_codes_leave_no_nav_link_anywhere()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("giftcodes.list", "off");

        var html = await Page(f.CreateClient(), "/");

        Assert.DoesNotContain("data-nav=\"gift-codes\"", html);
    }

    [Fact]
    public async Task Arabic_page_is_right_to_left_with_the_five_tabs()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/", arabic: true);

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Equal(5, Regex.Matches(html, "class=\"tab\"").Count);
    }

    [Fact]
    public async Task Signed_in_player_with_a_home_kingdom_sees_the_kingdom_chip()
    {
        using var f = PersonalHomeTests.NewSite(new FakeMightPulseClient());
        await PersonalHomeTests.SiteHome(f, 2585);
        var player = await PersonalHomeTests.PlayerAsync(f);
        await PersonalHomeTests.SaveAsync(player, "1241");

        var html = await (await player.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains("class=\"kingdom-chip\"", html);
        Assert.Contains("href=\"/kingdoms/1241\"", html);
        // The accessible name starts with the visible "#1241": no aria-label overrides the chip's text.
        var chip = Regex.Match(html, "<a class=\"kingdom-chip\"[^>]*>").Value;
        Assert.DoesNotContain("aria-label", chip);
        Assert.Contains("<span class=\"visually-hidden\">Kingdom</span>", html);
    }

    [Fact]
    public async Task Phone_more_sheet_reaches_every_page_of_scout_and_events()
    {
        using var f = new SiteFactory();
        var sheet = TabBar(await Page(f.CreateClient(), "/"));

        foreach (var section in new[] { "players", "alliances", "kingdoms", "events", "sign-ups", "bear-hunt" })
            Assert.Contains($"data-nav=\"{section}\"", sheet);
        Assert.Contains("id=\"kc-more-scout\"", sheet);
        Assert.Contains("id=\"kc-more-events\"", sheet);
    }

    [Fact]
    public async Task Hidden_scout_pages_leave_no_scout_group_in_the_sheet()
    {
        using var f = new SiteFactory();
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("alliance.lookup", "off");

        var html = await Page(f.CreateClient(), "/");

        Assert.DoesNotContain("id=\"kc-more-scout\"", html);
        Assert.DoesNotContain("data-nav=\"alliances\"", TabBar(html));
        Assert.Contains("id=\"kc-more-events\"", html);
    }

    [Fact]
    public async Task Kingdom_chip_is_absent_when_there_is_no_home()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/");

        Assert.DoesNotContain("class=\"kingdom-chip\"", html);
    }

    [Fact]
    public async Task Shell_has_no_jquery_script()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/");

        Assert.DoesNotContain("jquery", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Desktop_tabs_with_several_links_are_native_details_menus_and_no_framework_script_loads()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/");
        var nav = TopNav(html);

        Assert.Matches("<details class=\"dropdown topnav-item\">\\s*<summary class=\"topnav-link topnav-btn\"[^>]*data-tab=\"more\"", nav);
        Assert.Contains("<ul class=\"dropdown-menu\">", nav);
        Assert.DoesNotContain("data-bs-", html);
        Assert.DoesNotContain("bootstrap", html, StringComparison.OrdinalIgnoreCase);
        Assert.All(Regex.Matches(html, "<script src=\"([^\"?]+)").Select(m => m.Groups[1].Value), src => Assert.StartsWith("/js/", src)); // ours only
        Assert.Contains("/js/site.js", html);
    }
}
