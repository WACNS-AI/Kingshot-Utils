using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Search.Controllers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The v2 spotlight search: the fragment the dialog fetches (/search/suggest) and the full page (/search).</summary>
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

        var fragment = await GetAsync(f, "/search/suggest?q=" + q);
        Assert.Contains("data-spot-fragment", fragment);
        Assert.Contains("data-spot-count=\"0\"", fragment);
        Assert.Contains("class=\"k-spot-hint\"", fragment);
        Assert.DoesNotContain("role=\"option\"", fragment);
        Assert.DoesNotContain("data-spot-empty", fragment); // a hint to type more, not "nothing found"
        Assert.DoesNotContain("<html", fragment);

        var page = await GetAsync(f, "/search?q=" + q);
        Assert.DoesNotContain("data-search-group", page);
        Assert.Contains("k-search-hint", page);
    }

    [Fact]
    public async Task Missing_query_is_too_short()
    {
        using var f = await WithAllianceAsync();
        Assert.Contains("class=\"k-spot-hint\"", await GetAsync(f, "/search/suggest"));
        Assert.Contains("k-search-hint", await GetAsync(f, "/search"));
    }

    [Fact]
    public async Task Spaces_only_is_too_short()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/search/suggest?q=%20%20%20%20");
        Assert.Contains("data-spot-count=\"0\"", html);
        Assert.Contains("k-spot-hint", html);
        Assert.DoesNotContain("data-spot-empty", html);
        Assert.DoesNotContain("data-spot-group", html);
    }

    [Fact]
    public async Task Players_alliances_and_pages_are_grouped_with_links()
    {
        using var f = await WithAllianceAsync();

        var players = await GetAsync(f, "/search/suggest?q=ungfu");
        Assert.Contains("data-spot-group=\"players\"", players);
        Assert.Contains("role=\"option\"", players);
        Assert.Contains("href=\"/players/134423818\"", players);
        Assert.Contains("href=\"/players/search?q=ungfu\"", players); // see all
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", players);

        var alliances = await GetAsync(f, "/search/suggest?q=nam");
        Assert.Contains("data-spot-group=\"alliances\"", alliances);
        Assert.Contains("href=\"/alliances/1241/NAM\"", alliances);

        var pages = await GetAsync(f, "/search/suggest?q=gift");
        Assert.Contains("data-spot-group=\"pages\"", pages);
        Assert.Contains("href=\"/gift-codes\"", pages);
        Assert.DoesNotContain("data-spot-group=\"players\"", pages);
    }

    [Fact]
    public async Task Digits_add_a_kingdom_group()
    {
        using var f = await WithAllianceAsync();

        var html = await GetAsync(f, "/search/suggest?q=1241");
        Assert.Contains("data-spot-group=\"kingdoms\"", html);
        Assert.Contains("href=\"/kingdoms/1241\"", html);

        // A governor id is still an exact address to a player, next to the kingdom.
        var id = await GetAsync(f, "/search/suggest?q=183828662");
        Assert.Contains("href=\"/players/183828662\"", id);
        Assert.Contains("data-spot-group=\"kingdoms\"", id);

        // Letters only: no kingdom.
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", await GetAsync(f, "/search/suggest?q=nam"));
        // Digits too large for a kingdom number are not one.
        Assert.DoesNotContain("data-spot-group=\"kingdoms\"", await GetAsync(f, "/search/suggest?q=99999999999"));
    }

    [Fact]
    public async Task Hidden_feature_groups_are_omitted()
    {
        using var f = await WithAllianceAsync();
        Assert.Contains("data-spot-group=\"players\"", await GetAsync(f, "/search/suggest?q=ungfu"));
        Assert.Contains("href=\"/players\"", await GetAsync(f, "/search/suggest?q=players"));

        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("alliance.lookup", "off");
        await access.SaveAsync("giftcodes.list", "off");

        var players = await GetAsync(f, "/search/suggest?q=ungfu");
        Assert.DoesNotContain("data-spot-group=\"players\"", players);
        Assert.DoesNotContain("/players/134423818", players);
        Assert.DoesNotContain("data-spot-group=\"alliances\"", await GetAsync(f, "/search/suggest?q=nam"));
        // The menu's page for a hidden feature is not offered either.
        Assert.DoesNotContain("href=\"/players\"", await GetAsync(f, "/search/suggest?q=players"));
        Assert.DoesNotContain("href=\"/gift-codes\"", await GetAsync(f, "/search/suggest?q=gift"));
        // And the full page agrees.
        Assert.DoesNotContain("data-search-group=\"players\"", await GetAsync(f, "/search?q=ungfu"));
    }

    [Fact]
    public async Task Html_in_query_is_encoded()
    {
        using var f = await WithAllianceAsync();
        const string q = "<script>alert(1)</script>";
        var encoded = Uri.EscapeDataString(q);

        var fragment = await GetAsync(f, "/search/suggest?q=" + encoded);
        Assert.DoesNotContain("<script", fragment, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;", fragment);

        var page = await GetAsync(f, "/search?q=" + encoded);
        // The page's own scripts are external modules; the query adds none and never lands unescaped in the field.
        Assert.DoesNotContain("<script>alert", page);
        Assert.Contains("value=\"&lt;script&gt;alert(1)&lt;/script&gt;\"", page);

        var quote = await GetAsync(f, "/search?q=" + Uri.EscapeDataString("\"><img src=x onerror=alert(1)>"));
        Assert.DoesNotContain("<img src=x", quote);
    }

    [Fact]
    public async Task Search_page_works_without_js()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/search?q=ungfu");

        // A plain GET form to the same page, results as plain links.
        Assert.Contains("<form class=\"k-search-form\" method=\"get\" action=\"/search\" role=\"search\">", html);
        Assert.Contains("name=\"q\"", html);
        Assert.Contains("data-search-group=\"players\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Matches("<h1[^>]*>Search</h1>", html);
        // The shell's search buttons are links to this page, so they work before (or without) the script.
        Assert.Contains("href=\"/search\" data-k-spotlight-open", html);
        // The results are in the server's HTML: nothing here waits for a script.
        var inline = Regex.Matches(html, "<script(?![^>]*\\bsrc=)[^>]*>.*?</script>", RegexOptions.Singleline);
        Assert.Empty(inline);
    }

    [Fact]
    public async Task Search_page_with_no_match_says_so()
    {
        using var f = await WithAllianceAsync();
        var html = await GetAsync(f, "/search?q=zzzzqqq");
        Assert.Contains("k-empty", html);
        Assert.Contains("zzzzqqq", html);
    }

    [Fact]
    public async Task Shell_hosts_the_spotlight_in_its_three_slots()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/admin/style")).Content.ReadAsStringAsync();

        Assert.Single(Regex.Matches(html, "<dialog class=\"k-spot\" id=\"k-spotlight\""));
        Assert.Equal(2, Regex.Matches(html, "data-k-spotlight-open").Count); // top bar and tab bar
        var dialog = html[html.IndexOf("<dialog class=\"k-spot\"", StringComparison.Ordinal)..];
        dialog = dialog[..dialog.IndexOf("</dialog>", StringComparison.Ordinal)];
        Assert.Contains("role=\"combobox\"", dialog);
        Assert.Contains("aria-expanded=\"false\"", dialog);
        Assert.Contains("aria-controls=\"k-spot-list\"", dialog);
        Assert.Contains("role=\"status\"", dialog);
        Assert.Contains("/js/k/spotlight.js", html);
    }

    [Fact]
    public async Task Suggest_is_rate_limited_and_not_cached()
    {
        var suggest = typeof(SearchController).GetMethod(nameof(SearchController.Suggest))!;
        Assert.Equal(
            LiveApiRateLimiting.SuggestionsPolicyName,
            suggest.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName
        );
        var cache = suggest.GetCustomAttribute<ResponseCacheAttribute>();
        Assert.NotNull(cache);
        Assert.True(cache.NoStore);
        Assert.Equal(0, cache.Duration);

        using var f = new SiteFactory();
        using var client = f.CreateClient();
        using var first = await client.GetAsync("/search/suggest?q=ab");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("no-store", first.Headers.CacheControl?.ToString());

        // The policy allows a fixed number a minute per client; the one after it is turned away.
        HttpStatusCode last = first.StatusCode;
        for (var i = 0; i < 130 && last != HttpStatusCode.TooManyRequests; i++)
        {
            using var res = await client.GetAsync("/search/suggest?q=ab");
            last = res.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }
}
