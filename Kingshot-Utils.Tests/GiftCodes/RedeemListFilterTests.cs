using System.Text.RegularExpressions;
using Kingshot_Utils.Features.GiftCodes.Controllers;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Tests.Admin;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>Admin → Auto-redeem: the registered-ID and proxy lists fold away and filter on the server.</summary>
public partial class RedeemListFilterTests
{
    [GeneratedRegex("data-player=\"(\\d+)\"")]
    private static partial Regex PlayerRow();

    [GeneratedRegex("<tr [^>]*data-proxy=\"([^\"]+)\"")]
    private static partial Regex ProxyRow();

    private static Task AddPlayerAsync(
        RedeemEnv env,
        string id,
        string? name = null,
        string? tag = null,
        string source = "self",
        bool paused = false,
        int minutesAgo = 0
    ) =>
        env.Db.ExecuteAsync(
            """
            INSERT INTO gift_code_players (governor_id, kid, nickname, alliance_tag, source, paused, paused_reason, created_utc, updated_utc)
            VALUES (@id, 1241, @name, @tag, @source, @paused, IF(@paused, 'owner', NULL), @created, @created)
            """,
            new
            {
                id,
                name,
                tag,
                source,
                paused,
                created = RedeemEnv.T0.UtcDateTime.AddMinutes(-minutesAgo),
            }
        );

    private static async Task<(string Html, List<string> Rows)> PlayersAsync(AdminSession owner, string query = "")
    {
        var html = await (await owner.GetAsync("/admin/gift-redeem" + query)).Content.ReadAsStringAsync();
        return (html, PlayerRow().Matches(html).Select(m => m.Groups[1].Value).ToList());
    }

    [Fact]
    public async Task Registered_ids_filter_by_text_state_and_source()
    {
        using var env = new RedeemEnv();
        await AddPlayerAsync(env, "111111111", "Hero_One", "NAM", minutesAgo: 3);
        await AddPlayerAsync(env, "222222222", "Archer", "XYZ", source: "sync", paused: true, minutesAgo: 2);
        await AddPlayerAsync(env, "333111333", "Mage", "NAM", source: "owner", minutesAgo: 1);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var (all, rows) = await PlayersAsync(owner);
        Assert.Equal(["333111333", "222222222", "111111111"], rows); // newest first
        Assert.Contains("id=\"players-list\"", all);
        Assert.Contains("data-players-matches=\"3\"", all);
        Assert.DoesNotContain("data-players-filter-clear", all);

        // Text matches part of the ID, the name or the tag.
        Assert.Equal(["333111333", "111111111"], (await PlayersAsync(owner, "?pq=111")).Rows);
        Assert.Equal(["222222222"], (await PlayersAsync(owner, "?pq=arch")).Rows);
        Assert.Equal(["333111333", "111111111"], (await PlayersAsync(owner, "?pq=nam")).Rows);
        // An underscore is a character, not a wildcard.
        Assert.Equal(["111111111"], (await PlayersAsync(owner, "?pq=o_o")).Rows);
        Assert.Empty((await PlayersAsync(owner, "?pq=r_o")).Rows);

        Assert.Equal(["222222222"], (await PlayersAsync(owner, "?ps=paused")).Rows);
        Assert.Equal(["333111333", "111111111"], (await PlayersAsync(owner, "?ps=active")).Rows);
        Assert.Equal(["333111333"], (await PlayersAsync(owner, "?psrc=owner&pq=nam")).Rows);

        var (none, noRows) = await PlayersAsync(owner, "?pq=nobody");
        Assert.Empty(noRows);
        Assert.Contains("data-players-none-match", none);
        Assert.Contains("data-players-filter-clear", none);
        // A filtered list opens its fold.
        Assert.Matches("<details id=\"players-list\" class=\"k-fold\" open=\"open\"", none);

        // Unknown values are ignored: the whole list.
        Assert.Equal(3, (await PlayersAsync(owner, "?ps=gone&psrc=robot&before=-4")).Rows.Count);
    }

    [Fact]
    public async Task Registered_ids_come_in_pages_and_a_big_list_starts_folded()
    {
        const int pageSize = 50; // the admin list size setting's default
        using var env = new RedeemEnv();
        for (var i = 0; i < pageSize + 5; i++)
            await AddPlayerAsync(env, (100000000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), minutesAgo: i);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var (first, rows) = await PlayersAsync(owner);
        Assert.Equal(pageSize, rows.Count);
        Assert.Equal("100000000", rows[0]);
        Assert.Contains("data-players-pager", first);
        var older = Regex.Match(first, "<a(?=[^>]*rel=\"next\")[^>]*href=\"(/admin/gift-redeem[?]before=[0-9]+-100000049#players)\"");
        Assert.True(older.Success, "an Older link on the first page");
        Assert.DoesNotContain("data-pager-newer", first);
        Assert.Matches("<details id=\"players-list\" class=\"k-fold\">", first); // closed: no open attribute

        var (second, rows2) = await PlayersAsync(owner, older.Groups[1].Value["/admin/gift-redeem".Length..].Replace("#players", ""));
        Assert.Equal(5, rows2.Count);
        Assert.Equal("100000050", rows2[0]);
        Assert.Equal("100000054", rows2[^1]);
        Assert.Contains("href=\"/admin/gift-redeem#players\"", second); // Newest
        Assert.DoesNotContain("data-pager-older", second);

        // Filters and cursors travel together, and a cursor past the end is simply empty.
        Assert.Single((await PlayersAsync(owner, "?pq=054")).Rows);
        Assert.Empty((await PlayersAsync(owner, "?before=1-100000000")).Rows);
    }

    [Fact]
    public async Task Proxies_filter_by_text_status_and_type_and_keep_the_player_filter()
    {
        using var env = new RedeemEnv();
        await AddPlayerAsync(env, "111111111", "Hero");
        var owner = await AdminSession.SignedInAsync(env.Site);
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks5://203.0.113.7:1080\nhttp://198.51.100.9:3128\nsocks5://203.0.113.8:1080", ["type"] = "http" }
        );
        await env.Get<RedeemProxyTasks>().Completion;
        // "Check all" marks one as not working; it stays in the list.
        env.ProxyCheck.Dead.Add("socks5://203.0.113.8:1080");
        await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/proxies/check", new());
        await env.Get<RedeemProxyTasks>().Completion;

        async Task<List<string>> Shown(string query) =>
            ProxyRow()
                .Matches(await (await owner.GetAsync("/admin/gift-redeem" + query)).Content.ReadAsStringAsync())
                .Select(m => m.Groups[1].Value)
                .ToList();

        Assert.Equal(["socks5://203.0.113.7:1080", "http://198.51.100.9:3128", "socks5://203.0.113.8:1080"], await Shown(""));
        Assert.Equal(["http://198.51.100.9:3128"], await Shown("?xq=198.51"));
        Assert.Equal(["http://198.51.100.9:3128"], await Shown("?xq=3128"));
        Assert.Equal(["socks5://203.0.113.7:1080", "socks5://203.0.113.8:1080"], await Shown("?xt=socks5"));
        Assert.Equal(["socks5://203.0.113.7:1080", "http://198.51.100.9:3128"], await Shown("?xs=working"));
        Assert.Equal(["socks5://203.0.113.8:1080"], await Shown("?xs=failed&xt=socks5"));
        Assert.Empty(await Shown("?xs=unchecked"));

        var html = await (await owner.GetAsync("/admin/gift-redeem?xt=socks4&pq=hero")).Content.ReadAsStringAsync();
        Assert.Contains("data-proxies-none-match", html);
        Assert.Contains("data-proxies-matches=\"0\"", html);
        Assert.Contains("data-proxies-stored=\"3\"", html); // the stored count is never filtered
        // Each list's form carries the other list's filter; clearing one keeps the other.
        Assert.Contains("<input type=\"hidden\" name=\"pq\" value=\"hero\" />", html);
        Assert.Matches("<a[^>]*data-proxies-filter-clear[^>]*href=\"/admin/gift-redeem[?]pq=hero#proxies\"", html);
        Assert.Contains("<input type=\"hidden\" name=\"xt\" value=\"socks4\" />", html);
    }

    [Fact]
    public async Task Filtering_proxies_keeps_the_registered_id_lists_cursor()
    {
        using var env = new RedeemEnv();
        await AddPlayerAsync(env, "111111111", "Hero");
        var owner = await AdminSession.SignedInAsync(env.Site);
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "socks5://203.0.113.7:1080", ["type"] = "http" }
        );
        await env.Get<RedeemProxyTasks>().Completion;

        var html = await (await owner.GetAsync("/admin/gift-redeem?xt=socks5&before=1-100000000")).Content.ReadAsStringAsync();
        // The proxy filter form posts the cursor back, and clearing the proxy filter keeps it too.
        Assert.Contains("<input type=\"hidden\" name=\"before\" value=\"1-100000000\" />", html);
        Assert.Matches("<a[^>]*data-proxies-filter-clear[^>]*href=\"/admin/gift-redeem[?]before=1-100000000#proxies\"", html);

        var newer = await (await owner.GetAsync("/admin/gift-redeem?xt=socks5&after=1-100000000")).Content.ReadAsStringAsync();
        Assert.Contains("<input type=\"hidden\" name=\"after\" value=\"1-100000000\" />", newer);

        // No cursor: nothing is added.
        var plain = await (await owner.GetAsync("/admin/gift-redeem?xt=socks5")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("name=\"before\"", plain);
    }

    [Theory]
    [InlineData(null, null, null, false)]
    [InlineData("  ", "", "", false)]
    [InlineData("x", null, null, true)]
    [InlineData(null, "paused", null, true)]
    [InlineData(null, null, "sync", true)]
    public void Player_filter_reads_only_known_values(string? q, string? state, string? source, bool any)
    {
        var f = PlayerListFilter.From(q, state, source);
        Assert.Equal(any, f.Any);
    }

    [Fact]
    public void Proxy_filter_cuts_long_text_and_drops_unknown_values()
    {
        var f = ProxyListFilter.From(new string('a', 200), "dead", "ftp");
        Assert.Equal(ProxyListFilter.MaxQuery, f.Q!.Length);
        Assert.Null(f.State);
        Assert.Null(f.Type);
    }
}
