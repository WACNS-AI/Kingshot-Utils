using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// The shell every page shares: the five destinations by job (a top navigation with popover menus from 1024px, a tab bar below
/// with a strip of the tab's pages), the Me sheet, the language button, the kingdom chip, the canonical address and the Arabic layout.
/// </summary>
public class ShellTests
{
    private const string ArabicCookie = ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar";
    private static readonly string[] TabIds = ["home", "codes", "alliance", "scout", "kvk"];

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
        Regex.Match(html, $"<(?:a|button)\\b[^>]*class=\"k-tab\"[^>]*data-tab=\"{id}\"[^>]*>").Value;

    private static string TopNav(string html)
    {
        var start = html.IndexOf("<nav class=\"k-topnav\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no desktop nav");
        return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
    }

    /// <summary>The bottom bar (the strip of the tab's pages under the header also holds links that wear the k-tab class).</summary>
    private static string BottomBar(string html)
    {
        var start = html.IndexOf("<nav class=\"k-tabbar\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no tab bar");
        return html[start..html.IndexOf("</nav>", start, StringComparison.Ordinal)];
    }

    /// <summary>The Me sheet: a dialog that follows the tab bar (the bottom sheet contract of K/_Sheet).</summary>
    private static string MeSheet(string html)
    {
        Assert.Contains("<nav class=\"k-tabbar\"", html);
        var start = html.IndexOf("<dialog class=\"k-sheet k-sheet--me\" id=\"me-sheet\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "no Me sheet");
        return html[start..html.IndexOf("</dialog>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Bottom_bar_has_exactly_five_tabs_in_order()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        var bar = BottomBar(html);
        Assert.Equal(5, Regex.Matches(bar, "class=\"k-tab\"").Count);
        var ids = Regex.Matches(bar, "<(?:a|button)\\b[^>]*class=\"k-tab\"[^>]*data-tab=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(TabIds, ids);
        Assert.DoesNotContain("more-sheet", html);
        Assert.DoesNotContain("lang-select", html);
    }

    [Fact]
    public async Task Alliance_pages_mark_the_alliance_tab_as_current()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.Contains("aria-current=\"page\"", TabTag(html, "alliance"));
        Assert.DoesNotContain("aria-current=\"page\"", TabTag(html, "home"));
    }

    [Fact]
    public async Task Home_tab_is_current_only_on_the_home_page()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient();

        var home = await Page(client, "/");
        Assert.Contains("aria-current=\"page\"", TabTag(home, "home"));
        Assert.DoesNotContain("aria-current=\"page\"", TabTag(await Page(client, "/bear-hunt"), "home"));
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
    public async Task Desktop_menu_has_the_same_five_tabs_with_the_others_in_popovers()
    {
        using var f = new SiteFactory();
        var nav = TopNav(await Page(f.CreateClient(), "/bear-hunt"));

        foreach (var id in TabIds)
            Assert.Contains($"data-tab=\"{id}\"", nav);
        Assert.Contains("data-nav=\"alliance.bear\"", nav); // Alliance's pages live in its popover
        Assert.Contains("data-nav=\"scout.kingdoms\"", nav); // Scout's pages live in its popover
        Assert.Contains("data-nav=\"kvk.pairings\"", nav);
    }

    [Fact]
    public async Task Me_sheet_signed_out_holds_appearance_and_privacy_and_no_account_link()
    {
        using var f = new SiteFactory();
        var html = await Page(new UserSession(f).Client, "/bear-hunt");
        var sheet = MeSheet(html);

        Assert.Contains("data-nav=\"me.appearance\"", sheet);
        Assert.Contains("data-nav=\"me.privacy\"", sheet);
        Assert.DoesNotContain("data-nav=\"me.account\"", html);
        Assert.DoesNotContain("data-nav=\"me.admin\"", html);
        Assert.DoesNotContain("action=\"/signout\"", html);
        // The Me button is on every screen, signed in or not, and opens the sheet.
        Assert.Matches("<a class=\"k-acct-btn k-me-btn\" href=\"#me-sheet\" data-k-sheet=\"me-sheet\"", html);
    }

    [Fact]
    public async Task Signed_in_visitor_reaches_account_appearance_privacy_and_sign_out_in_the_me_sheet()
    {
        using var f = PersonalHomeTests.NewSite(new FakeMightPulseClient());
        var player = await PersonalHomeTests.PlayerAsync(f);

        var html = await (await player.GetAsync("/bear-hunt")).Content.ReadAsStringAsync();
        var sheet = MeSheet(html);

        foreach (var key in new[] { "me.account", "me.appearance", "me.privacy" })
            Assert.Contains($"data-nav=\"{key}\"", sheet);
        Assert.DoesNotContain("data-nav=\"me.admin\"", sheet);
        Assert.Matches(
            "<a class=\"k-acct-btn\" href=\"#me-sheet\" data-k-sheet=\"me-sheet\" aria-haspopup=\"dialog\" aria-label=\"Account menu: [^\"]+\"",
            html
        );
        Assert.Contains("data-account-menu", html);
        // Sign out stays a POST with its antiforgery token.
        var signOut = Regex
            .Match(sheet, "<form method=\"post\" action=\"/signout\">(?:(?!</form>).)*</form>", RegexOptions.Singleline)
            .Value;
        Assert.Contains("<button type=\"submit\" class=\"k-more-link\">Sign out</button>", signOut);
        Assert.Contains("name=\"__RequestVerificationToken\"", signOut);
        // The Advisor moved to the Today tab.
        Assert.Contains("data-nav=\"home.advisor\"", TopNav(html));
    }

    [Fact]
    public async Task Hidden_gift_codes_leave_no_nav_link_anywhere()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("giftcodes.list", "off");

        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("data-tab=\"codes\"", html);
    }

    [Fact]
    public async Task Arabic_page_is_right_to_left_with_the_five_tabs()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt", arabic: true);

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Equal(5, Regex.Matches(BottomBar(html), "class=\"k-tab\"").Count);
    }

    [Fact]
    public async Task Signed_in_player_with_a_home_kingdom_sees_the_kingdom_chip()
    {
        using var f = PersonalHomeTests.NewSite(new FakeMightPulseClient());
        await PersonalHomeTests.SiteHome(f, 2585);
        var player = await PersonalHomeTests.PlayerAsync(f);
        await PersonalHomeTests.SaveAsync(player, "1241");

        var html = await (await player.GetAsync("/bear-hunt")).Content.ReadAsStringAsync();

        Assert.Contains("class=\"k-kchip\"", html);
        Assert.Contains("href=\"/kingdoms/1241\"", html);
        // The accessible name starts with the visible "#1241": no aria-label overrides the chip's text.
        var chip = Regex.Match(html, "<a class=\"k-kchip\"[^>]*>").Value;
        Assert.DoesNotContain("aria-label", chip);
        Assert.Contains("<span class=\"k-sr\">Kingdom</span>", html);
    }

    [Fact]
    public async Task Phone_strip_lists_every_page_of_the_active_tab_on_every_page_of_it()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient();

        var html = await Page(client, "/bear-hunt");
        var strip = Regex.Match(html, "<div class=\"k-subnav\" data-subnav=\"alliance\">.*?</nav>", RegexOptions.Singleline).Value;
        Assert.NotEmpty(strip);
        Assert.Contains("aria-label=\"Pages in Alliance\"", strip);
        // Member activity is the owner's until the owner opens it: a guest's strip has the other three.
        foreach (var href in new[] { "/alliance", "/sign-ups", "/bear-hunt" })
            Assert.Contains($"href=\"{href}\"", strip);
        Assert.Matches("class=\"k-tab is-active\" href=\"/bear-hunt\" aria-current=\"page\"", strip);

        // A detail page of Scout shows the Scout strip with Kingdoms active (it used to show none).
        var detail = await Page(client, "/kingdoms/240");
        Assert.Contains("data-subnav=\"scout\"", detail);
        Assert.Matches("class=\"k-tab is-active\" href=\"/kingdoms\" aria-current=\"page\"", detail);
    }

    [Fact]
    public async Task A_tab_with_one_visible_page_has_no_strip()
    {
        using var f = new SiteFactory();

        var html = await Page(f.CreateClient(), "/gift-codes");

        Assert.DoesNotContain("class=\"k-subnav\"", html);
    }

    [Fact]
    public async Task Hidden_lookups_leave_no_search_or_compare_item()
    {
        using var f = new SiteFactory();
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("alliance.lookup", "off");

        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("data-nav=\"scout.search\"", html);
        Assert.DoesNotContain("data-nav=\"scout.compare\"", html);
        Assert.DoesNotContain("data-nav=\"alliance.mine\"", html);
        // Scout keeps Kingdoms alone for a guest (My targets is signed-in), so the tab is a plain link to it.
        Assert.Contains("data-tab=\"scout\"", html);
        Assert.Contains("href=\"/kingdoms\"", html);
        Assert.Contains("data-nav=\"alliance.signups\"", html);
    }

    [Fact]
    public async Task Kingdom_chip_is_absent_when_there_is_no_home()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("class=\"k-kchip\"", html);
    }

    [Fact]
    public async Task Shell_has_no_jquery_script()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("jquery", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Desktop_tabs_with_several_links_are_native_popovers_and_no_framework_script_loads()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");
        var nav = TopNav(html);

        // Each multi-link tab is a button that opens the popover holding its links; ids pair them up.
        foreach (var id in new[] { "home", "alliance", "scout", "kvk" })
        {
            Assert.Matches(
                $"<button type=\"button\" class=\"k-topnav-link k-topnav-btn\" popovertarget=\"nav-pop-{id}\" aria-controls=\"nav-pop-{id}\" data-tab=\"{id}\"",
                nav
            );
            Assert.Matches($"<div class=\"k-pop\" id=\"nav-pop-{id}\" popover>", nav);
        }
        // Codes has one page: a plain link.
        Assert.Matches("<a class=\"k-topnav-link\" href=\"/gift-codes\" data-tab=\"codes\"", nav);
        Assert.Contains("class=\"k-pop-link\" href=\"/kingdoms\" data-nav=\"scout.kingdoms\"", nav);
        Assert.DoesNotContain("<details", nav);
        Assert.DoesNotContain("dropdown", html);
        Assert.DoesNotContain("data-bs-", html);
        Assert.DoesNotContain("bootstrap", html, StringComparison.OrdinalIgnoreCase);
        Assert.All(Regex.Matches(html, "<script (?:type=\"module\" )?src=\"([^\"?]+)").Select(m => m.Groups[1].Value), src => Assert.StartsWith("/js/", src)); // ours only
        Assert.Contains("<script type=\"module\" src=\"/js/k/core.js?v=", html);
    }

    [Fact]
    public async Task Current_page_is_marked_on_its_tab_and_on_its_link_in_the_popover()
    {
        using var f = new SiteFactory();
        var nav = TopNav(await Page(f.CreateClient(), "/bear-hunt"));

        Assert.Matches("<button[^>]*data-tab=\"alliance\" aria-current=\"page\"", nav);
        Assert.Matches("data-nav=\"alliance.bear\" aria-current=\"page\"", nav);
        Assert.DoesNotMatch("data-nav=\"alliance.signups\" aria-current", nav);
    }

    [Fact]
    public async Task The_language_button_replaces_the_select_and_lists_each_language_in_its_own_name()
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("<select", html.Substring(0, html.IndexOf("<main", StringComparison.Ordinal)));
        Assert.DoesNotContain("k-lang-go", html);
        Assert.Matches("<button type=\"button\" class=\"k-langbtn\" popovertarget=\"lang-pop\"", html);
        var pop = Regex.Match(html, "<div class=\"k-pop k-pop--acct\" id=\"lang-pop\" popover>.*?</form>", RegexOptions.Singleline).Value;
        Assert.Contains("action=\"/language/set\"", pop);
        Assert.Matches("<button type=\"submit\" class=\"k-pop-link\" name=\"culture\" value=\"en\" lang=\"en\" aria-current=\"true\">English</button>", pop);
        Assert.Matches("name=\"culture\" value=\"ar\" lang=\"ar\"[^>]*>العربية</button>", pop);
        // Without popovers it is a link to the Appearance page's language section.
        Assert.Contains("href=\"/appearance#language\"", html);
    }

    [Fact]
    public async Task The_language_button_can_be_switched_off()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { LanguageButton = false });

        var html = await Page(f.CreateClient(), "/bear-hunt");

        Assert.DoesNotContain("lang-pop", html);
    }

    [Theory]
    [InlineData(false, "EN")]
    [InlineData(true, "ع")]
    public async Task The_language_button_names_the_current_language_briefly(bool arabic, string label)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt", arabic);

        Assert.Contains($"<span class=\"k-langbtn-name\" lang=\"{(arabic ? "ar" : "en")}\">{label}</span>", html);
    }

    [Theory]
    [InlineData(false, "EN")]
    [InlineData(true, "ع")]
    public async Task The_language_button_accessible_name_contains_its_visible_text(bool arabic, string label)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt", arabic);

        var name = Regex.Match(html, "<button type=\"button\" class=\"k-langbtn\"[^>]*aria-label=\"([^\"]*)\"").Groups[1].Value;
        Assert.Contains(label, name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "Main menu", "Tab bar")]
    [InlineData(true, "القائمة الرئيسية", "شريط التنقل السفلي")]
    public async Task The_two_main_navigations_have_distinct_labels(bool arabic, string header, string tabBar)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/bear-hunt", arabic);

        Assert.Contains($"<nav class=\"k-topnav\" aria-label=\"{header}\">", html);
        Assert.Contains($"<nav class=\"k-tabbar\" aria-label=\"{tabBar}\">", html);
        Assert.NotEqual(header, tabBar);
    }

    [Theory]
    [InlineData(false, "Unofficial fan tool, not affiliated with <bdi dir=\"ltr\" class=\"k-nowrap\">Century Games</bdi>.</p>")]
    [InlineData(true, "ولا علاقة لها بشركة <bdi dir=\"ltr\" class=\"k-nowrap\">Century Games</bdi>.</p>")]
    public async Task The_footer_name_is_one_isolate_with_the_full_stop_outside(bool arabic, string expected)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/privacy", arabic);

        Assert.Contains(expected, html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_kvk_tab_label_stays_latin_in_every_language(bool arabic)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), "/privacy", arabic);

        Assert.Matches(@"data-tab=""kvk""[^>]*>\s*<span class=""k-tab-ico"">.*?</span>\s*<span class=""k-tab-label"">\s*<bdi dir=""ltr"">KvK</bdi>\s*</span>", html.ReplaceLineEndings(" "));
    }

    [Theory]
    [InlineData("/", "http://localhost/")]
    [InlineData("/intel?q=abc&page=2", "http://localhost/intel?page=2&q=abc")]
    [InlineData("/intel?utm_source=chat&type=alliances&fbclid=x1&gclid=y2&utm_medium=post", "http://localhost/intel?type=alliances")]
    [InlineData("/privacy?culture=ar&refreshed=1", "http://localhost/privacy")]
    [InlineData("/no/such/page?b=2&a=1", "http://localhost/no/such/page?a=1&b=2")]
    public async Task Every_page_names_its_canonical_address_with_its_sorted_query_minus_tracking(string path, string canonical)
    {
        using var f = new SiteFactory();
        var html = await Page(f.CreateClient(), path);

        var links = Regex
            .Matches(html, "<link rel=\"canonical\" href=\"([^\"]*)\"/>")
            .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value))
            .ToList();
        Assert.Equal([canonical], links);
    }

    [Fact]
    public async Task Canonical_address_follows_the_scheme_the_proxy_forwarded()
    {
        using var f = new SiteFactory()
            .ConfigureTestServices(s => s.AddSingleton<IStartupFilter>(new PeerStartupFilter("10.1.2.3")))
            .WithConfig("ForwardedHeaders:KnownProxies:0", "10.1.2.3");
        using var req = new HttpRequestMessage(HttpMethod.Get, "/privacy");
        req.Headers.Add("X-Forwarded-Proto", "https");
        req.Headers.Add("X-Forwarded-For", "203.0.113.9");
        using var res = await f.CreateClient().SendAsync(req);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Contains("<link rel=\"canonical\" href=\"https://localhost/privacy\"/>", html);
    }

    /// <summary>The breakpoint where the top bar takes the five destinations from the tab bar (DESIGN.md, Layout).</summary>
    [Fact]
    public void Top_navigation_replaces_the_tab_bar_from_1024px()
    {
        var css = AppCss();
        var wide = MediaBodies(css, "(min-width: 64rem)").First(b => b.Contains(".k-tabbar", StringComparison.Ordinal));

        Assert.Matches(@"\.k-tabbar\s*\{\s*display:\s*none", wide);
        Assert.Matches(@"\.k-topnav\s*\{[^}]*display:\s*flex[^}]*flex-wrap:\s*nowrap", wide);
        // 1024 to 1279px: the secondary pieces step aside so the bar keeps one row in both languages.
        var narrow = MediaBodies(css, "(min-width: 64rem) and (max-width: 79.98rem)").First(b => b.Contains(".k-brand-name", StringComparison.Ordinal));
        Assert.Matches(@"\.k-brand-name\s*\{[^}]*clip-path", narrow);
        Assert.Matches(@"\.k-kchip-tag,\s*\.k-clock-local\s*\{\s*display:\s*none", narrow);
    }

    [Fact]
    public void Popovers_are_raised_sheets_placed_under_their_button()
    {
        var css = AppCss();

        // The script sets where a menu opens (--k-pop-top / --k-pop-start / --k-pop-end); the sheet itself is fixed, on the raised surface.
        Assert.Matches(
            @"\.k-pop\s*\{[^}]*position:\s*fixed[^}]*inset-block-start:\s*var\(--k-pop-top[^}]*background:\s*var\(--k-surface\)[^}]*box-shadow:\s*var\(--k-shadow-2\)",
            css
        );
        Assert.Matches(@"\.k-pop--acct\s*\{[^}]*inset-inline-end:\s*var\(--k-pop-end", css);
        // Without popovers at all, the tab bar stays, with the strip of the tab's pages, and the language link takes the button's place.
        Assert.Matches(@"@supports not selector\(:popover-open\)\s*\{\s*\.k-pop\s*\{\s*display:\s*none;\s*\}", css);
        Assert.Matches(@"@supports not selector\(:popover-open\)[^@]*\.k-tabbar\s*\{\s*display:\s*flex", css);
        Assert.Matches(@"@supports not selector\(:popover-open\)[^@]*\.k-langbtn-link\s*\{\s*display:\s*inline-flex", css);
    }

    /// <summary>Pretends the TCP peer is <paramref name="peer"/> (TestServer has no real socket), as the tunnel's proxy would be.</summary>
    private sealed class PeerStartupFilter(string peer) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(
                    (ctx, nxt) =>
                    {
                        ctx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(peer);
                        return nxt();
                    }
                );
                next(app);
            };
    }

    private static string AppCss()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, "Kingshot-Utils", "wwwroot", "css", "app.css"));
    }

    /// <summary>The bodies of every <c>@media</c> block with exactly this query, in file order.</summary>
    private static IEnumerable<string> MediaBodies(string css, string query)
    {
        var from = 0;
        while (css.IndexOf("@media " + query + " {", from, StringComparison.Ordinal) is var start and >= 0)
        {
            var open = css.IndexOf('{', start);
            var depth = 0;
            var i = open;
            for (; i < css.Length; i++)
            {
                if (css[i] == '{')
                    depth++;
                else if (css[i] == '}' && --depth == 0)
                    break;
            }
            yield return css[(open + 1)..i];
            from = i;
        }
    }
}
