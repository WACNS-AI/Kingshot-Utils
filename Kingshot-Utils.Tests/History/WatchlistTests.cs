using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.History;

public sealed class WatchlistSite : IDisposable
{
    public HistorySite Env { get; } = new();

    public WatchlistSite() => TestSignInStartupFilter.UseTestSignIn(Env.Site);

    public void Dispose() => Env.Dispose();
}

public class WatchlistTests(WatchlistSite site) : IClassFixture<WatchlistSite>, IAsyncLifetime
{
    private HistorySite Env => site.Env;
    private static DateOnly T => HistorySite.Today;

    public Task InitializeAsync() => Env.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private WatchlistStore Store => Env.Get<WatchlistStore>();

    [Fact]
    public async Task Anyone_can_view_the_watchlist()
    {
        await Store.AddPlayerAsync(183828662, 45100435, null);
        await Store.AddAllianceAsync(1241, "NAM", 125000066, null);
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T, 1_000_000, gid: 183828662, name: "ManOfSteel");

        var (status, html) = await Env.GetAsync("/watchlist/featured");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/players/183828662\"", html);
        Assert.Contains("ManOfSteel", html);
        Assert.Contains("href=\"/alliances/1241/NAM\"", html);
        Assert.DoesNotContain("action=\"/watchlist/remove\"", html);
    }

    [Fact]
    public async Task Watchlist_and_quiet_pages_use_the_v2_shell_with_no_old_markup()
    {
        await Store.AddPlayerAsync(183828662, 45100435, null);
        var owner = await AdminSession.SignedInAsync(Env.Site);

        foreach (var url in new[] { "/watchlist/featured", "/history/quiet" })
        {
            var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

            Assert.Contains("class=\"k-page-header ", html);
            Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
        }
    }

    [Fact]
    public async Task Watched_change_carries_the_latest_snapshot_day()
    {
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T.AddDays(-7), 1_000_000, gid: 183828662, name: "ManOfSteel");
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T, 1_200_000, gid: 183828662, name: "ManOfSteel");
        await HistoryStoreTests.SeedAlliance(Env.Db, 125000066, T.AddDays(-7), "NAM", 10, name: "Nam");
        await HistoryStoreTests.SeedAlliance(Env.Db, 125000066, T, "NAM", 30, name: "Nam");
        var history = Env.Get<HistoryService>();

        var player = await history.WatchedPlayerChangeAsync(183828662, 45100435, CancellationToken.None);
        var alliance = await history.WatchedAllianceChangeAsync(1241, "NAM", 125000066, CancellationToken.None);

        Assert.Equal(new WatchedChange("ManOfSteel", 1_200_000, 200_000, T), player);
        Assert.Equal(new WatchedChange("Nam", 30, 20, T), alliance);
    }

    [Fact]
    public async Task Watched_change_without_a_snapshot_is_all_null()
    {
        var history = Env.Get<HistoryService>();

        Assert.Equal(new WatchedChange(null, null, null, null), await history.WatchedPlayerChangeAsync(999, 999, CancellationToken.None));
        Assert.Equal(
            new WatchedChange(null, null, null, null),
            await history.WatchedAllianceChangeAsync(1241, "NOP", 777, CancellationToken.None)
        );
    }

    [Fact]
    public async Task Only_the_owner_sees_watch_buttons()
    {
        var owner = await AdminSession.SignedInAsync(Env.Site);
        Assert.Contains("data-watch", await (await owner.GetAsync("/players/183828662")).Content.ReadAsStringAsync());
        Assert.Contains("data-watch", await (await owner.GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync());

        Assert.DoesNotContain("data-watch", (await Env.GetAsync("/players/183828662")).Html);
        var user = await UserSession.SignedInAsync(Env.Site, new ExternalIdentity("Google", "w1", "Watcher", null, false, null));
        Assert.DoesNotContain("data-watch", await (await user.GetAsync("/players/183828662")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_the_owner_can_add_or_remove()
    {
        var fields = new Dictionary<string, string>
        {
            ["kind"] = "player",
            ["governorId"] = "183828662",
            ["uid"] = "45100435",
            ["returnUrl"] = "/players/183828662",
        };
        var anon = await new AdminSession(Env.Site).PostFormAsync("/players/183828662", "/watchlist/add", fields);
        Assert.NotEqual("/players/183828662", anon.Headers.Location?.OriginalString);
        var user = await UserSession.SignedInAsync(Env.Site, new ExternalIdentity("Google", "w2", "Visitor", null, false, null));
        var signedIn = await user.PostFormAsync("/players/183828662", "/watchlist/add", fields);
        Assert.NotEqual("/players/183828662", signedIn.Headers.Location?.OriginalString);
        Assert.Empty(await Store.ListAsync());

        var owner = await AdminSession.SignedInAsync(Env.Site);
        var added = await owner.PostFormAsync("/players/183828662", "/watchlist/add", fields);
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Equal("/players/183828662", added.Headers.Location!.OriginalString);
        await owner.PostFormAsync("/players/183828662", "/watchlist/add", fields);
        var entry = Assert.Single(await Store.ListAsync());
        Assert.Equal(45100435L, entry.Uid);

        var outside = await owner.PostFormAsync(
            "/players/183828662",
            "/watchlist/add",
            new(fields) { ["returnUrl"] = "https://evil.example/" }
        );
        Assert.Equal("/watchlist/featured", outside.Headers.Location!.OriginalString);

        var removed = await owner.PostFormAsync(
            "/watchlist/featured",
            "/watchlist/remove",
            new() { ["id"] = entry.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }
        );
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.Empty(await Store.ListAsync());
    }

    [Fact]
    public async Task Owner_adds_from_the_watch_button_form_and_removes_from_the_watchlist_form()
    {
        var owner = await AdminSession.SignedInAsync(Env.Site);

        // The Watch button on a player and on an alliance page is a form; the page's own fields are what get posted.
        var playerPage = (await owner.GetAsync("/players/183828662")).Content.ReadAsStringAsync().Result;
        var watchPlayer = RenderedForm.One(playerPage, "/watchlist/add");
        Assert.Equal(["governorId", "kind", "returnUrl", "uid"], watchPlayer.Offered);
        Assert.Equal(HttpStatusCode.Redirect, (await watchPlayer.SubmitAsync(owner, "/players/183828662")).StatusCode);
        var alliancePage = (await owner.GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync().Result;
        var watchAlliance = RenderedForm.One(alliancePage, "/watchlist/add");
        Assert.Equal(HttpStatusCode.Redirect, (await watchAlliance.SubmitAsync(owner, "/alliances/1241/NAM")).StatusCode);
        Assert.Equal(2, (await Store.ListAsync()).Count);

        // Each row of the watchlist has a remove form carrying its id and where to come back to.
        var list = (await owner.GetAsync("/watchlist/featured")).Content.ReadAsStringAsync().Result;
        var removes = RenderedForm.With(list, "/watchlist/remove");
        Assert.Equal(2, removes.Count);
        Assert.All(removes, r => Assert.Equal(["id", "returnUrl"], r.Offered));
        foreach (var remove in removes)
            Assert.Equal(HttpStatusCode.Redirect, (await remove.SubmitAsync(owner, "/watchlist/featured")).StatusCode);
        Assert.Empty(await Store.ListAsync());
    }

    [Fact]
    public async Task Watchlist_shows_7_day_change_or_not_available()
    {
        await Store.AddPlayerAsync(183828662, 45100435, null);
        await Store.AddPlayerAsync(55555555, 5, null);
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T.AddDays(-7), 1_000_000, gid: 183828662, name: "ManOfSteel");
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T, 1_500_000, gid: 183828662, name: "ManOfSteel");
        await HistoryStoreTests.SeedPlayer(Env.Db, 5, T, 7, gid: 55555555, name: "OnlyToday");

        var html = (await Env.GetAsync("/watchlist/featured")).Html;

        Assert.Contains("&#x2B;500K", html);
        Assert.Matches("OnlyToday</span>\\s*<span class=\"k-row__meta\" dir=\"auto\">[^<]*<bdi[^>]*>Not available</bdi>", html);
    }

    [Fact]
    public async Task Watchlist_keeps_its_lede_and_isolates_the_signed_change_with_a_tone()
    {
        await Store.AddPlayerAsync(183828662, 45100435, null);
        await Store.AddPlayerAsync(66666666, 6, null);
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T.AddDays(-7), 1_000_000, gid: 183828662, name: "Riser");
        await HistoryStoreTests.SeedPlayer(Env.Db, 45100435, T, 1_500_000, gid: 183828662, name: "Riser");
        await HistoryStoreTests.SeedPlayer(Env.Db, 6, T.AddDays(-7), 2_000_000, gid: 66666666, name: "Faller");
        await HistoryStoreTests.SeedPlayer(Env.Db, 6, T, 1_000_000, gid: 66666666, name: "Faller");

        var html = (await Env.GetAsync("/watchlist/featured")).Html;

        Assert.Contains("Players and alliances the site follows every day", html);
        Assert.Matches("<bdi dir=\"ltr\" class=\"k-hist-change\" data-sign=\"1\"><span class=\"k-sr\">Up</span>&#x2B;500K</bdi>", html);
        Assert.Matches("<bdi dir=\"ltr\" class=\"k-hist-change\" data-sign=\"-1\"><span class=\"k-sr\">Down</span>", html);
    }

    [Fact]
    public async Task Watchlist_pages_players_and_alliances_separately()
    {
        var settings = Env.Get<Kingshot_Utils.Settings.ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { ListPageSize = 2 });
        try
        {
            for (var i = 1; i <= 5; i++)
                await Store.AddPlayerAsync(100 + i, null, null);
            for (var i = 1; i <= 3; i++)
                await Store.AddAllianceAsync(2000 + i, "A" + i, null, null);

            var first = (await Env.GetAsync("/watchlist/featured")).Html;
            Assert.Equal(2, WatchRows(first, "player"));
            Assert.Equal(2, WatchRows(first, "alliance"));

            var pp3 = (await Env.GetAsync("/watchlist/featured?pp=3")).Html;
            Assert.Equal(1, WatchRows(pp3, "player"));
            Assert.Equal(2, WatchRows(pp3, "alliance"));

            var ap2 = (await Env.GetAsync("/watchlist/featured?ap=2")).Html;
            Assert.Equal(2, WatchRows(ap2, "player"));
            Assert.Equal(1, WatchRows(ap2, "alliance"));
        }
        finally
        {
            await settings.SaveAsync((await settings.GetAsync()) with { ListPageSize = 25 });
        }
    }

    /// <summary>The feed rows inside one kind's section.</summary>
    private static int WatchRows(string html, string kind)
    {
        var start = html.IndexOf($"data-watchlist=\"{kind}\"", StringComparison.Ordinal);
        if (start < 0)
            return 0;
        var end = html.IndexOf("</section>", start, StringComparison.Ordinal);
        return Regex.Matches(html[start..end], "<div class=\"k-watch-item").Count;
    }
}
