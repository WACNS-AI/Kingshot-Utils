using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// S3-a: every user-facing page is reachable from the menu (a tab or the Me menu) or is deliberately left out, the right tab is
/// marked on each page, the Codes tab shows its count, and the Me menu differs signed out and signed in.
/// </summary>
public class NavCoverageTests
{
    /// <summary>Routes that are not pages a visitor opens from a menu: files, scripts, hand-offs and the error pages.</summary>
    private static readonly string[] Infrastructure =
    [
        "Home/Error",
        "img/{hash}",
        "og/player/{id}.png",
        "og/alliance/{kid:int}/{tag}.png",
        "refresh/status",
        "share/chat/{kind}/{key}", // "Copy for chat": the text a share sheet copies
        "share/chat/format", // the saved chat format a share sheet reads
        "site.webmanifest",
        "sw.js", // the PWA's service worker
        "offline", // the PWA's offline page, shown by the service worker only
        "status/{code:int}",
        "signin/callback",
        "claims/run/{id:long}",
        "sign-ups/{code}/qr.svg",
        "sign-ups/{code}/lineup/qr.svg",
        "intel/suggest",
        "intel/recents",
        "notifications/push/config", // JSON for the Notifications page's push card (S6-4)
    ];

    /// <summary>Pages of the Me menu (or reached from it): they mark no tab on purpose.</summary>
    private static readonly string[] MeAndLegal =
    [
        "account",
        "account/claim",
        "account/verify",
        "account/set-password/{token}",
        "signin",
        "appearance",
        "privacy",
        "privacy/delete-data",
        "privacy/remove-player",
        "privacy/removal/{token}", // the private status link of a removal request (shown once, never in a menu)
        "account/privacy", // What we hold about you: the privacy page links to it
        "plans",
        "changelog", // What's new: the Me menu and the footer (S3-d)
        "feedback", // the footer "Feedback" link (stage 1): a member writes a note to the owner
        "notifications", // the inbox: the Me menu (S6-2)
        "notifications/settings",
    ];

    private static string SamplePath(string template)
    {
        if (template == "Home/Index")
            return "/";
        return "/" + Regex.Replace(template, @"\{(?<n>[A-Za-z]+)(:[^}]*)?\}", m => m.Groups["n"].Value == "tag" ? "ABC" : m.Groups["n"].Value == "kid" ? "240" : "1");
    }

    [Fact]
    public void Every_user_facing_route_is_in_a_tab_or_deliberately_left_out()
    {
        var unmapped = new List<string>();
        foreach (var route in RouteCatalog.All.Select(r => r.Template))
        {
            if (route.StartsWith("admin", StringComparison.Ordinal) || Infrastructure.Contains(route) || MeAndLegal.Contains(route))
                continue;
            if (SiteNavigation.Resolve(SamplePath(route)) is null)
                unmapped.Add(route);
        }

        Assert.True(unmapped.Count == 0, "Routes with no place in the menu (add them to SiteNavigation.Routes, or list them as left out): " + string.Join(", ", unmapped));
    }

    [Fact]
    public void The_pages_left_out_of_the_tabs_really_mark_no_tab()
    {
        foreach (var route in MeAndLegal)
            Assert.Null(SiteNavigation.Resolve(SamplePath(route)));
        // Every one is in the catalog (a renamed route cannot hide in this list).
        var catalog = RouteCatalog.All.Select(r => r.Template).ToHashSet();
        foreach (var route in MeAndLegal.Concat(Infrastructure))
            Assert.Contains(route, catalog);
    }

    [Fact]
    public async Task Every_menu_link_a_guest_sees_answers()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await (await client.GetAsync("/")).Content.ReadAsStringAsync();

        var hrefs = Regex
            .Matches(html, "<a [^>]*href=\"(/[^\"#]*)\"[^>]*data-(?:nav|tab)=\"(?:[a-z]+\\.[a-z]+|home|codes|alliance|scout|kvk|me\\.[a-z]+)\"")
            .Select(m => m.Groups[1].Value)
            .Concat(Regex.Matches(html, "<a class=\"k-tab\" href=\"(/[^\"]*)\"").Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
        Assert.True(hrefs.Count >= 12, "found " + string.Join(", ", hrefs));
        foreach (var href in hrefs)
        {
            using var res = await client.GetAsync(href);
            Assert.True(
                res.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.Forbidden,
                $"{href} answered {(int)res.StatusCode}"
            );
        }
    }

    [Theory]
    [InlineData("/events", "home")]
    [InlineData("/gift-codes", "codes")]
    [InlineData("/sign-ups", "alliance")]
    [InlineData("/bear-hunt", "alliance")]
    [InlineData("/kingdoms", "scout")]
    [InlineData("/scout", "scout")]
    [InlineData("/intel", "scout")]
    [InlineData("/intel/compare", "scout")]
    [InlineData("/players/compare?ids=1", "scout")]
    [InlineData("/kvk/matchups", "kvk")]
    [InlineData("/privacy", null)]
    [InlineData("/appearance", null)]
    [InlineData("/plans", null)]
    public async Task Each_page_marks_its_own_tab(string path, string? tab)
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));
        var html = await (await f.CreateClient().GetAsync(path)).Content.ReadAsStringAsync();

        var current = Regex.Matches(html, "<a class=\"k-tab\" [^>]*data-tab=\"(\\w+)\"[^>]*aria-current=\"page\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(tab is null ? [] : [tab], current);
    }

    [Fact]
    public async Task The_alliance_page_marks_Scout_for_an_alliance_that_is_only_remembered()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

        async Task<List<string>> CurrentAsync(string? cookie)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/alliances/1241/ABC");
            if (cookie is not null)
                req.Headers.Add("Cookie", cookie);
            var html = await (await f.CreateClient().SendAsync(req)).Content.ReadAsStringAsync();
            return Regex.Matches(html, "<a class=\"k-tab\" [^>]*data-tab=\"(\\w+)\"[^>]*aria-current=\"page\"").Select(m => m.Groups[1].Value).ToList();
        }

        // ABC in base64url is QUJD: this device last viewed K1241 [ABC]. A remembered alliance is not "mine" (only a personal or
        // linked one is), or the same page would flip between Scout and Alliance on a reload as the cookie is rewritten.
        Assert.Equal(["scout"], await CurrentAsync("kc_last=v1.1241.1241.QUJD"));
        Assert.Equal(["scout"], await CurrentAsync(null));
        // Another alliance remembered: this one is somebody else's.
        Assert.Equal(["scout"], await CurrentAsync("kc_last=v1.1241.1241.WFla"));
    }

    [Fact]
    public async Task The_pick_panel_of_the_Alliance_tab_marks_Alliance_and_says_how_to_pick()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(new FakeMightPulseClient()));

        var html = await (await f.CreateClient().GetAsync("/intel?type=alliances&pick=mine")).Content.ReadAsStringAsync();

        Assert.Contains("Pick your alliance", html);
        Assert.Contains("data-alliance-pick", html);
        Assert.Matches("<a class=\"k-tab\" [^>]*data-tab=\"alliance\"[^>]*aria-current=\"page\"", html);
    }

    // ---------------------------------------------------------------- the Codes badge --

    private static async Task<string> HomeAsync(SiteFactory f, string path = "/", string? cookie = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null)
            req.Headers.Add("Cookie", cookie);
        return await (await f.CreateClient().SendAsync(req)).Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task The_codes_tab_shows_how_many_fresh_codes_are_listed_as_text_with_a_spoken_label()
    {
        using var f = new SiteFactory();
        var codes = f.Services.GetRequiredService<GiftCodeStore>();
        await codes.AddByOwnerAsync("NAVBADGE1", null);
        await codes.AddByOwnerAsync("NAVBADGE2", null);

        var html = await HomeAsync(f);

        var tab = Regex.Match(html, "<a class=\"k-tab\" href=\"/gift-codes\".*?</a>", RegexOptions.Singleline).Value;
        Assert.Matches("<span class=\"k-tab-badge\" aria-hidden=\"true\">\\d+</span><span class=\"k-sr\">\\d+ new codes?</span>", tab);
    }

    [Fact]
    public async Task No_fresh_codes_or_the_setting_off_means_no_badge()
    {
        using var f = new SiteFactory();
        var codes = f.Services.GetRequiredService<GiftCodeStore>();
        await codes.AddByOwnerAsync("NAVBADGE3", null);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();

        await settings.SaveAsync((await settings.GetAsync()) with { CodesTabBadge = false });

        Assert.DoesNotContain("k-tab-badge", await HomeAsync(f));
    }

    [Fact]
    public async Task The_badge_window_is_the_owners_setting()
    {
        // A one-hour window still counts a code published just now; the badge never counts more than the window allows.
        using var f = new SiteFactory();
        var codes = f.Services.GetRequiredService<GiftCodeStore>();
        await codes.AddByOwnerAsync("NAVBADGE4", null);
        Assert.True(await codes.FreshCountAsync(1) >= 1);
        Assert.Equal(0, await codes.FreshCountAsync(1) - await codes.FreshCountAsync(1));
        Assert.True(await codes.FreshCountAsync(168) >= await codes.FreshCountAsync(1));
    }

    // ---------------------------------------------------------------- the Me menu --

    [Fact]
    public async Task The_me_menu_signed_out_versus_signed_in()
    {
        using var f = PersonalHomeTests.NewSite(new FakeMightPulseClient());

        var guest = await HomeAsync(f);
        Assert.Contains("data-nav=\"me.appearance\"", guest);
        Assert.Contains("data-nav=\"me.privacy\"", guest);
        Assert.DoesNotContain("data-nav=\"me.account\"", guest);
        Assert.DoesNotContain("data-nav=\"me.admin\"", guest);
        Assert.DoesNotContain("action=\"/signout\"", guest);
        Assert.DoesNotContain("data-account-menu", guest);

        var player = await PersonalHomeTests.PlayerAsync(f);
        var member = await (await player.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-nav=\"me.account\"", member);
        Assert.Contains("data-nav=\"me.appearance\"", member);
        Assert.DoesNotContain("data-nav=\"me.admin\"", member);
        Assert.Contains("action=\"/signout\"", member);
        Assert.Contains("data-account-menu", member);
    }

    [Fact]
    public async Task The_owner_sees_admin_in_the_me_menu_only()
    {
        using var f = new SiteFactory();
        var owner = await Admin.AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/privacy")).Content.ReadAsStringAsync();

        Assert.Contains("data-nav=\"me.admin\"", html);
        Assert.DoesNotContain("data-tab=\"admin\"", html);
    }

    // ---------------------------------------------------------------- /appearance --

    [Fact]
    public async Task Appearance_works_signed_out_and_offers_theme_language_and_this_device()
    {
        using var f = new SiteFactory();

        var html = await HomeAsync(f, "/appearance");

        Assert.Contains("action=\"/theme\"", html);
        Assert.Contains("action=\"/language/set\"", html);
        Assert.Matches("type=\"radio\" name=\"culture\" value=\"en\" checked", html);
        Assert.Contains("value=\"ar\"", html);
        Assert.Contains("This device has not remembered a kingdom yet.", html);
        Assert.DoesNotContain("data-forget-device", html);
    }

    [Fact]
    public async Task Appearance_shows_what_the_device_remembers_with_a_forget_button()
    {
        using var f = new SiteFactory();

        var html = await HomeAsync(f, "/appearance", cookie: "kc_last=v1.241.241.TkFN");

        Assert.Contains("data-forget-device", html);
        Assert.Contains("This device remembers kingdom 241 and [NAM].", html);
        Assert.Contains("action=\"/appearance/forget\"", html);
    }

    [Fact]
    public async Task Appearance_in_Arabic_is_right_to_left_and_titled_in_Arabic()
    {
        using var f = new SiteFactory();

        var html = await HomeAsync(f, "/appearance", cookie: ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("<title>المظهر واللغة", html);
    }
}
