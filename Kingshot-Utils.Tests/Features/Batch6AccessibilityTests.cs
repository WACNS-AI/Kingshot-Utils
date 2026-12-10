using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.History;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Batch 6 regression sweep: Arabic (RTL) rendering, folds without JavaScript, pager links and hidden features.</summary>
public class Batch6AccessibilityTests(HistorySite env) : IClassFixture<HistorySite>, IAsyncLifetime
{
    private const long Aid = 125000066;
    private static DateOnly T => HistorySite.Today;

    public async Task InitializeAsync() => await env.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<string> GetArabicHtml(GiftCodeEnv gifts, string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("Cookie", ".AspNetCore.Culture=c%3Dar%7Cuic%3Dar");
        var res = await gifts.Site.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static async Task<string> Html(AdminSession owner, string url) => await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

    [Theory]
    [InlineData("/gift-codes")]
    [InlineData("/watchlist/featured")]
    public async Task Arabic_pages_are_rtl_with_ltr_codes(string url)
    {
        string html;
        if (url == "/gift-codes")
        {
            using var gifts = new GiftCodeEnv();
            await gifts.Codes.AddByOwnerAsync("VIP777", null);
            html = await GetArabicHtml(gifts, url);
        }
        else
        {
            await env.Get<WatchlistStore>().AddPlayerAsync(183828662, 45100435, null);
            await HistoryStoreTests.SeedPlayer(env.Db, 45100435, T, 1_000_000, gid: 183828662); // no name: the ID is what shows
            var (status, page) = await env.GetAsync(url, "ar");
            Assert.Equal(HttpStatusCode.OK, status);
            html = page;
        }

        Assert.Contains("dir=\"rtl\"", html);
        if (url == "/gift-codes")
        {
            var codes = Regex.Matches(html, "<code class=\"k-giftcode__text\"[^>]*>").Select(m => m.Value).ToList();
            Assert.Single(codes);
            Assert.All(codes, code => Assert.Contains("dir=\"ltr\"", code));
        }
        else
        {
            Assert.Contains("data-watchlist=\"player\"", html);
            Assert.Matches("<span class=\"k-row__title\" dir=\"auto\">183828662</span>", html);
        }
    }

    [Fact]
    public async Task Pages_without_folds_js_still_show_the_top_task()
    {
        using var gifts = new GiftCodeEnv();
        await gifts.Codes.AddByOwnerAsync("TOP00001", null);
        var giftHtml = await (await gifts.Site.CreateClient().GetAsync("/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-giftcode=\"TOP00001\"", giftHtml); // the active list is open without ?open

        await SeedQuietAsync();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var quietHtml = await Html(owner, "/history/quiet?a=1241/NAM");
        Assert.Matches("data-quiet-group=\"quiet\"[^>]*>\\s*<p[^>]*>[^<]*</p>\\s*<details[^>]*\\sopen", quietHtml); // the Quiet fold is open with no JavaScript
        Assert.Contains("Still", quietHtml);
        Assert.DoesNotMatch("data-quiet-group=\"signals\"[^>]*\\sopen", quietHtml); // the other folds stay closed
    }

    [Fact]
    public async Task Every_pager_link_keeps_the_other_query_parameters()
    {
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { ListPageSize = 2 });
        try
        {
            var store = env.Get<WatchlistStore>();
            for (var i = 1; i <= 5; i++)
                await store.AddPlayerAsync(100 + i, null, null);
            for (var i = 1; i <= 3; i++)
                await store.AddAllianceAsync(2000 + i, "A" + i, null, null);

            var html = (await env.GetAsync("/watchlist/featured?ap=2&pp=1")).Html;

            var playerPager = PagerBlock(html, "pp");
            Assert.Contains("href=\"/watchlist/featured?ap=2&amp;pp=2\" rel=\"next\"", playerPager);
            foreach (var href in Hrefs(playerPager))
                Assert.Contains("ap=2", href);

            var alliancePager = PagerBlock(html, "ap");
            foreach (var href in Hrefs(alliancePager))
                Assert.Contains("pp=1", href);
        }
        finally
        {
            await settings.SaveAsync((await settings.GetAsync()) with { ListPageSize = 25 });
        }
    }

    [Fact]
    public async Task Hidden_features_stay_hidden()
    {
        using var hidden = new HistorySite();
        var access = hidden.Get<FeatureAccessStore>();
        await access.SaveAsync(HistoryFeatures.Watchlist, Audiences.Off);
        await access.SaveAsync(HistoryFeatures.Quiet, Audiences.Off);
        await access.SaveAsync("intel.targets", Audiences.Off);
        var owner = await AdminSession.SignedInAsync(hidden.Site);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/watchlist/featured")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/history/quiet")).StatusCode);

        var page = await Html(owner, "/privacy");
        Assert.DoesNotContain("data-nav=\"scout.targets\"", page);
        Assert.DoesNotContain("data-nav=\"alliance.activity\"", page);
    }

    /// <summary>The home alliance with one member who never signals, so the Quiet fold has a row.</summary>
    private async Task SeedQuietAsync()
    {
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "NAM",
                EventReliabilityMinEvents = 1,
                QuietMembersDays = new SiteSettings().QuietMembersDays,
                QuietMembersAnyAlliance = true,
                ListPageSize = new SiteSettings().ListPageSize,
            }
        );
        await HistoryStoreTests.SeedAlliance(env.Db, Aid, T, "NAM", 1);
        await HistoryStoreTests.SeedRoster(env.Db, Aid, T, true, 2);
        for (var i = 8; i >= 0; i--)
            await HistoryStoreTests.SeedPlayer(env.Db, 2, T.AddDays(-i), 2000, aid: Aid, tag: "NAM", gid: 102, name: "Still");
    }

    /// <summary>The markup of one pager nav (<c>data-pager="param"</c>).</summary>
    private static string PagerBlock(string html, string param)
    {
        var start = html.IndexOf($"data-pager=\"{param}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no {param} pager");
        var end = html.IndexOf("</nav>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private static IEnumerable<string> Hrefs(string block) =>
        Regex.Matches(block, "href=\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace("&amp;", "&"));
}
