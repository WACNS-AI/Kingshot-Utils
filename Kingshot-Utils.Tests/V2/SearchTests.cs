using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Search.Controllers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 spotlight search: the fragment the dialog fetches (/intel/suggest) and the full page (/intel).</summary>
public class SearchTests
{
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>A site that holds one stored alliance (NAM, kingdom 1241) with its members, so the search index has rows.</summary>
    private static async Task<SiteFactory> WithAllianceAsync()
    {
        var f = new SiteFactory();
        await f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy("alliance:1241:NAM", Fixture("alliance_full.json"), MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
        return f;
    }

    private static async Task<string> GetAsync(SiteFactory f, string url)
    {
        using var res = await f.CreateClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("u")]
    [InlineData("%20")]
    public async Task Empty_and_short_queries_say_too_short(string q)
    {
        using var f = await WithAllianceAsync();

        var fragment = await GetAsync(f, "/intel/suggest?q=" + q);
        Assert.Contains("data-spot-fragment", fragment);
        Assert.Contains("data-spot-count=\"0\"", fragment);
        Assert.Contains("class=\"k-spot-hint\"", fragment);
        Assert.DoesNotContain("role=\"option\"", fragment);
        Assert.DoesNotContain("data-spot-empty", fragment); // a hint to type more, not "nothing found"
        Assert.DoesNotContain("<html", fragment);

        var page = await GetAsync(f, "/intel?q=" + q);
        Assert.DoesNotContain("data-search-group", page);
        Assert.Contains("k-search-hint", page);
    }

    [Fact]
    public async Task Missing_query_is_too_short()
    {
        using var f = await WithAllianceAsync();
        Assert.Contains("class=\"k-spot-hint\"", await GetAsync(f, "/intel/suggest"));
        Assert.Contains("k-search-hint", await GetAsync(f, "/intel"));
    }

    [Fact]
    public async Task Spaces_only_is_too_short()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/intel/suggest?q=%20%20%20%20");
        Assert.Contains("data-spot-count=\"0\"", html);
        Assert.Contains("k-spot-hint", html);
        Assert.DoesNotContain("data-spot-empty", html);
        Assert.DoesNotContain("data-spot-group", html);
    }

    [Fact]
    public async Task Players_alliances_and_pages_are_grouped_with_links()
    {
        using var f = await WithAllianceAsync();

        var players = await GetAsync(f, "/intel/suggest?q=ungfu");
        Assert.Contains("data-spot-group=\"players\"", players);
        Assert.Contains("role=\"option\"", players);
        Assert.Contains("href=\"/players/134423818\"", players);
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", players);

        var alliances = await GetAsync(f, "/intel/suggest?q=nam");
        Assert.Contains("data-spot-group=\"alliances\"", alliances);
        Assert.Contains("href=\"/alliances/1241/NAM\"", alliances);

        var pages = await GetAsync(f, "/intel/suggest?q=gift");
        Assert.Contains("data-spot-group=\"pages\"", pages);
        Assert.Contains("href=\"/gift-codes\"", pages);
        Assert.DoesNotContain("data-spot-group=\"players\"", pages);
    }

    [Fact]
    public async Task Digits_add_a_kingdom_group()
    {
        using var f = await WithAllianceAsync();

        var html = await GetAsync(f, "/intel/suggest?q=1241");
        Assert.Contains("data-spot-group=\"kingdoms\"", html);
        Assert.Contains("href=\"/kingdoms/1241\"", html);

        // A governor id is not a kingdom number (kingdoms are 1 to 5 digits). One that is not stored gets no row for a guest: the live row is
        // for signed-in visitors (feature search.live-lookup; see UnifiedSearchTests).
        var id = await GetAsync(f, "/intel/suggest?q=183828662");
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", id);
        Assert.DoesNotContain("href=\"/players/183828662\"", id);
        // A stored one is found by its id.
        Assert.Contains("href=\"/players/134423818\"", await GetAsync(f, "/intel/suggest?q=134423818"));

        // Letters only: no kingdom.
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", await GetAsync(f, "/intel/suggest?q=nam"));
        // Digits too large for a kingdom number are not one.
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", await GetAsync(f, "/intel/suggest?q=99999999999"));
    }

    [Fact]
    public async Task A_kingdom_number_is_found_whatever_the_minimum_length()
    {
        using var f = await WithAllianceAsync(); // SearchMinChars is 2 by default

        var html = await GetAsync(f, "/intel/suggest?q=9");

        Assert.Contains("href=\"/kingdoms/9\"", html);
        Assert.DoesNotContain("data-spot-group=\"players\"", html);
        Assert.DoesNotContain("k-spot-hint", html);
        // Letters that are too short are still too short.
        Assert.Contains("k-spot-hint", await GetAsync(f, "/intel/suggest?q=n"));
    }

    [Fact]
    public async Task A_kingdom_hit_respects_the_browse_other_gate()
    {
        using var f = await WithAllianceAsync();
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 1000 });
        await f.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("kingdom.browse-other", Kingshot_Utils.Features.Access.Audiences.Owner);

        var other = await GetAsync(f, "/intel/suggest?q=1241");
        var home = await GetAsync(f, "/intel/suggest?q=1000");

        Assert.DoesNotContain("href=\"/kingdoms/1241\"", other); // the link would lead to a gate page
        Assert.Contains("href=\"/kingdoms/1000\"", home); // the home kingdom is never "other"
    }

    [Fact]
    public async Task The_result_count_is_plural_aware()
    {
        using var f = await WithAllianceAsync();
        static async Task<string> Status(SiteFactory f, string url, string culture)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
            using var res = await f.CreateClient().SendAsync(req);
            return Regex.Match(await res.Content.ReadAsStringAsync(), "data-spot-status=\"([^\"]*)\"").Groups[1].Value;
        }

        Assert.Equal("1 result", await Status(f, "/intel/suggest?q=9", "en"));
        Assert.Matches(@"^\d+ results$", await Status(f, "/intel/suggest?q=nam", "en"));
        var one = await Status(f, "/intel/suggest?q=9", "ar");
        Assert.DoesNotContain("1", one); // "one result" is a word in Arabic, not "1 <plural>"
        Assert.NotEmpty(one);
    }

    [Fact]
    public async Task The_too_short_text_uses_the_admin_minimum()
    {
        using var f = await WithAllianceAsync();
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SearchMinChars = 4 });

        Assert.Contains("at least 4 characters", await GetAsync(f, "/intel/suggest?q=abc"));
        Assert.Contains("at least 4 characters", await GetAsync(f, "/intel?q=abc"));
    }

    [Fact]
    public async Task Alliance_tags_are_isolated_in_both_directions()
    {
        using var f = await WithAllianceAsync();

        Assert.Contains("<bdi dir=\"ltr\">[NAM]</bdi>", await GetAsync(f, "/intel/suggest?q=nam"));
        Assert.Contains("<bdi dir=\"ltr\">[NAM]</bdi>", await GetAsync(f, "/intel?q=nam"));
        // A player's alliance tag in the line under the name too.
        Assert.Contains("<bdi dir=\"ltr\">[NAM]</bdi>", await GetAsync(f, "/intel/suggest?q=ungfu"));
    }

    [Fact]
    public async Task Suggestions_need_the_same_intel_gate_as_the_search_page()
    {
        using var f = await WithAllianceAsync();
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("intel.search", "signed-in");
        using var guest = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // The lookups stay public, but a guest the Intel search turns away gets no results from the spotlight either.
        var refused = await guest.GetAsync("/intel/suggest?q=ungfu");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain("/players/134423818", await refused.Content.ReadAsStringAsync());

        await access.SaveAsync("intel.search", "off");
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync("/intel/suggest?q=ungfu")).StatusCode);

        await access.SaveAsync("intel.search", "everyone");
        Assert.Contains("data-spot-group=\"players\"", await GetAsync(f, "/intel/suggest?q=ungfu"));
    }

    [Fact]
    public async Task Hidden_feature_groups_are_omitted()
    {
        using var f = await WithAllianceAsync();
        Assert.Contains("data-spot-group=\"players\"", await GetAsync(f, "/intel/suggest?q=ungfu"));
        Assert.Contains("href=\"/intel\"", await GetAsync(f, "/intel/suggest?q=search"));

        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("alliance.lookup", "off");
        await access.SaveAsync("giftcodes.list", "off");

        var players = await GetAsync(f, "/intel/suggest?q=ungfu");
        Assert.DoesNotContain("data-spot-group=\"players\"", players);
        Assert.DoesNotContain("/players/134423818", players);
        Assert.DoesNotContain("data-spot-group=\"alliances\"", await GetAsync(f, "/intel/suggest?q=nam"));
        // The menu's page for a hidden feature is not offered either.
        Assert.DoesNotContain("href=\"/intel\"", await GetAsync(f, "/intel/suggest?q=search"));
        Assert.DoesNotContain("href=\"/gift-codes\"", await GetAsync(f, "/intel/suggest?q=gift"));
        // And the full page agrees.
        Assert.DoesNotContain("data-search-group=\"players\"", await GetAsync(f, "/intel?q=ungfu"));
    }

    [Theory]
    [InlineData("signed-in")]
    [InlineData("plan:free")]
    public async Task A_lookup_that_needs_a_sign_in_or_plan_is_offered_only_to_visitors_it_is_open_to(string audience)
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        await f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy("alliance:1241:NAM", Fixture("alliance_full.json"), MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", audience);
        await access.SaveAsync("alliance.lookup", audience);

        // A guest gets neither group (a "hidden" gate is not the only closed one), in the fragment and on the page.
        var guest = new UserSession(f);
        foreach (var url in new[] { "/intel/suggest?q=ungfu", "/intel?q=ungfu", "/intel/suggest?q=nam", "/intel?q=nam" })
        {
            var html = await (await guest.GetAsync(url)).Content.ReadAsStringAsync();
            Assert.DoesNotContain("data-spot-group=\"players\"", html);
            Assert.DoesNotContain("data-search-group=\"players\"", html);
            Assert.DoesNotContain("data-spot-group=\"alliances\"", html);
            Assert.DoesNotContain("data-search-group=\"alliances\"", html);
            Assert.DoesNotContain("/players/134423818", html);
            Assert.DoesNotContain("/alliances/1241/NAM", html);
            // S3-c: the type does not just vanish; the visitor is told to sign in, with a link that returns to the search.
            Assert.Contains(url.Contains("suggest", StringComparison.Ordinal) ? "data-spot-signin=\"players\"" : "data-search-signin=\"players\"", html);
            Assert.Contains("/signin?returnUrl=%2Fintel", html);
        }

        if (audience == "signed-in")
        {
            var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "probe-user", name: "Probe"));
            var fragment = await (await user.GetAsync("/intel/suggest?q=ungfu")).Content.ReadAsStringAsync();
            Assert.Contains("data-spot-group=\"players\"", fragment);
            Assert.Contains("href=\"/players/134423818\"", fragment);
            var page = await (await user.GetAsync("/intel?q=nam")).Content.ReadAsStringAsync();
            Assert.Contains("data-search-group=\"alliances\"", page);
        }
    }

    [Fact]
    public async Task Html_in_query_is_encoded()
    {
        using var f = await WithAllianceAsync();
        const string q = "<script>alert(1)</script>";
        var encoded = Uri.EscapeDataString(q);

        var fragment = await GetAsync(f, "/intel/suggest?q=" + encoded);
        Assert.DoesNotContain("<script", fragment, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", fragment);

        var page = await GetAsync(f, "/intel?q=" + encoded);
        // The page's own scripts are external modules; the query adds none and never lands unescaped in the field.
        Assert.DoesNotContain("<script>alert", page);
        Assert.Contains("value=\"&lt;script&gt;alert(1)&lt;/script&gt;\"", page);

        var quote = await GetAsync(f, "/intel?q=" + Uri.EscapeDataString("\"><img src=x onerror=alert(1)>"));
        Assert.DoesNotContain("<img src=x", quote);
    }

    [Fact]
    public async Task Search_page_works_without_js()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/intel?q=ungfu");

        // A plain GET form to the same page, results as plain links.
        Assert.Contains("<form class=\"k-search-form k-intel-form\" method=\"get\" action=\"/intel\" role=\"search\"", html);
        Assert.Contains("name=\"q\"", html);
        Assert.Contains("data-search-group=\"players\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Matches("<h1[^>]*>Scout</h1>", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex\"/>", html);
        // The shell's search buttons are links to this page, so they work before (or without) the script.
        Assert.Contains("href=\"/intel\" data-k-spotlight-open", html);
        // The results are in the server's HTML: nothing here waits for a script.
        var inline = Regex.Matches(html, "<script(?![^>]*\\bsrc=)[^>]*>.*?</script>", RegexOptions.Singleline);
        Assert.Empty(inline);
    }

    [Fact]
    public async Task Search_page_with_no_match_says_so()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/intel?q=zzzzqqq");
        Assert.Contains("k-empty", html);
        Assert.Contains("zzzzqqq", html);
    }

    [Fact]
    public async Task Shell_hosts_the_spotlight_in_its_three_slots()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddShellProbes());
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/__test/k/app-shell")).Content.ReadAsStringAsync();

        Assert.Single(Regex.Matches(html, "<dialog class=\"k-spot\" id=\"k-spotlight\""));
        Assert.Equal(2, Regex.Matches(html, "data-k-spotlight-open").Count); // top bar and tab bar
        var dialog = html[html.IndexOf("<dialog class=\"k-spot\"", StringComparison.Ordinal)..];
        dialog = dialog[..dialog.IndexOf("</dialog>", StringComparison.Ordinal)];
        Assert.Contains("role=\"combobox\"", dialog);
        Assert.Contains("aria-expanded=\"false\"", dialog);
        Assert.Contains("aria-controls=\"k-spot-list\"", dialog);
        Assert.Contains("id=\"k-spot-list\" role=\"listbox\"", dialog); // always there, so aria-controls never dangles
        Assert.Matches("data-min=\"\\d+\"", dialog);
        Assert.Contains("role=\"status\"", dialog);
        Assert.Contains("/js/k/spotlight.js", html);
    }

    [Fact]
    public async Task Suggest_is_rate_limited_and_not_cached()
    {
        Assert.Equal(
            LiveApiRateLimiting.SuggestionsPolicyName,
            typeof(IntelController).GetMethod(nameof(IntelController.Index))!.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName
        );
        var suggest = typeof(IntelController).GetMethod(nameof(IntelController.Suggest))!;
        Assert.Equal(
            LiveApiRateLimiting.SuggestionsPolicyName,
            suggest.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName
        );
        var cache = suggest.GetCustomAttribute<ResponseCacheAttribute>();
        Assert.NotNull(cache);
        Assert.True(cache.NoStore);
        Assert.Equal(0, cache.Duration);

        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { SuggestionPermitsPerMinute = Kingshot_Utils.Settings.SiteSettings.MinSuggestionPermitsPerMinute });
        using var client = f.CreateClient();
        using var first = await client.GetAsync("/intel/suggest?q=ab");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("no-store", first.Headers.CacheControl?.ToString());

        // The setting is the allowance a minute per client: that many get through (the first is one of them), the next is turned away.
        var allowed = Kingshot_Utils.Settings.SiteSettings.MinSuggestionPermitsPerMinute;
        for (var i = 1; i < allowed; i++)
        {
            using var ok = await client.GetAsync("/intel/suggest?q=ab");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        using var over = await client.GetAsync("/intel/suggest?q=ab");
        Assert.Equal(HttpStatusCode.TooManyRequests, over.StatusCode);
    }
}
