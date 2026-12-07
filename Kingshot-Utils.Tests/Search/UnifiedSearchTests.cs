using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Search;

/// <summary>
/// S3-c: what <c>UnifiedSearch</c> adds to the old search, on a site that holds one stored alliance (NAM, kingdom 1241, members with town-center
/// levels 70 and 65): filters, the live ID row, opted-out players, kingdom previews, recents and the gates. These need the test database.
/// </summary>
public class UnifiedSearchTests
{
    private const string Kungfu = "134423818"; // KungfuQwerty, TC 70
    private const string Vague = "177028650"; // Vague88, TC 65

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static async Task<SiteFactory> SiteAsync(bool signIn = false)
    {
        var f = signIn ? TestSignInStartupFilter.UseTestSignIn(new SiteFactory()) : new SiteFactory();
        await f
            .Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(new StoredCopy("alliance:1241:NAM", Fixture("alliance_full.json"), MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));
        return f;
    }

    private static async Task<string> GetAsync(SiteFactory f, string url, int expected = 200)
    {
        using var res = await f.CreateClient().GetAsync(url);
        Assert.Equal((HttpStatusCode)expected, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static async Task SetAsync(SiteFactory f, string key, string json) =>
        Assert.True((await f.Services.GetRequiredService<ISettings>().SetAsync(key, json, null)).Ok, key);

    /// <summary>The removal list is read through a copy kept for up to a minute; a row inserted straight into the table needs the copy dropped (UndoAsync does that and deletes nothing here).</summary>
    private static Task DropRemovalCacheAsync(SiteFactory f) => f.Services.GetRequiredService<Kingshot_Utils.Features.SitePages.PlayerRemovals>().UndoAsync("0");

    private static Task<UserSession> SignedInAsync(SiteFactory f) => UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "search-user", name: "Searcher"));

    // ---- filters ----

    [Fact]
    public async Task Town_center_levels_come_from_the_roster_and_the_tc_filter_narrows_the_list()
    {
        using var f = await SiteAsync();
        await SetAsync(f, "search.filter_tc_ceiling", "100"); // the fixture's levels are 70 and 65

        var high = await GetAsync(f, "/intel?type=players&kid=1241&tmin=70");
        Assert.Contains("href=\"/players/" + Kungfu + "\"", high);
        Assert.DoesNotContain("href=\"/players/" + Vague + "\"", high);

        var low = await GetAsync(f, "/intel?type=players&kid=1241&tmax=66");
        Assert.Contains("href=\"/players/" + Vague + "\"", low);
        Assert.DoesNotContain("href=\"/players/" + Kungfu + "\"", low);

        // The row says what it knows: kingdom, TC, power.
        Assert.Contains("K1241", low);
        Assert.Contains("TC 65", low);
    }

    [Fact]
    public async Task A_search_by_filters_alone_needs_a_kingdom_or_an_alliance_tag()
    {
        using var f = await SiteAsync();

        var none = await GetAsync(f, "/intel?type=players&tmin=10");
        Assert.Contains("data-search-needscope", none);
        Assert.DoesNotContain("data-search-group=\"players\"", none);

        Assert.Contains("data-search-group=\"players\"", await GetAsync(f, "/intel?type=players&tag=NAM"));

        // Off: the owner may allow unscoped filter searches.
        await SetAsync(f, "search.filter_only_needs_scope", "false");
        Assert.DoesNotContain("data-search-needscope", await GetAsync(f, "/intel?type=players&pmin=1"));
    }

    [Fact]
    public async Task Players_without_a_stored_tc_level_are_counted_not_silently_dropped()
    {
        using var f = await SiteAsync();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO search_players (governor_id, nick_name, kid, alliance_tag, power, updated_utc) VALUES (900000001, 'NoTcMan', 1241, 'NAM', 1000, UTC_TIMESTAMP(6))");

        var html = await GetAsync(f, "/intel?type=players&q=NoTcMan&tmin=1");

        Assert.Contains("data-search-notc", html);
        Assert.Contains("1 players have no stored TC level", html);
        Assert.DoesNotContain("href=\"/players/900000001\"", html);
        Assert.Contains("href=\"/players/900000001\"", await GetAsync(f, "/intel?type=players&q=NoTcMan"));
    }

    [Fact]
    public async Task Filters_can_be_switched_off()
    {
        using var f = await SiteAsync();
        await SetAsync(f, "search.filters_enabled", "false");

        var html = await GetAsync(f, "/intel?type=players&kid=1241");
        Assert.DoesNotContain("data-intel-filters", html);
        Assert.DoesNotContain("data-search-group=\"players\"", html); // a filter-only search is just empty when filters are off
    }

    // ---- query shapes ----

    [Fact]
    public async Task The_exact_alliance_form_offers_the_alliance_and_marks_an_unknown_one_live()
    {
        using var f = await SiteAsync();

        var stored = await GetAsync(f, "/intel/suggest?q=1241%20NAM");
        Assert.Contains("href=\"/alliances/1241/NAM\"", stored);
        Assert.Contains("in kingdom 1241", stored);
        Assert.DoesNotContain("k-badge", stored); // it is stored, so not a live row

        var unknown = await GetAsync(f, "/intel/suggest?q=K240%2FZZZ");
        Assert.Contains("href=\"/alliances/240/ZZZ\"", unknown);
        Assert.Contains("k-badge", unknown);
    }

    [Fact]
    public async Task A_kingdom_row_shows_rank_power_players_and_the_kvk_opponent()
    {
        using var f = await SiteAsync();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO kingdom_snapshots (kid, day, power, player_count, alliance_count, data_utc) VALUES (240, UTC_DATE(), 2000000000, 2310, 40, UTC_TIMESTAMP(6)), (241, UTC_DATE(), 3000000000, 2000, 30, UTC_TIMESTAMP(6))");
        await db.ExecuteAsync("INSERT INTO kvk_matchups (kid, name, opponent_kid, opponent_name, season, stage, data_time) VALUES (240, 'Alpha', 241, 'Beta', 1, 'prep', UTC_TIMESTAMP(6))");

        var html = await GetAsync(f, "/intel/suggest?q=24");

        Assert.Contains("href=\"/kingdoms/240\"", html);
        Assert.Contains("href=\"/kingdoms/241\"", html);
        Assert.Contains("#2 by power", html);
        Assert.Contains("2,310 players", html);
        Assert.Contains("vs K241 (KvK)", html);
        Assert.DoesNotContain("as of", html); // today's snapshot is fresh
    }

    // ---- the live ID row ----

    [Fact]
    public async Task The_live_row_is_for_a_governor_id_that_is_not_stored_and_follows_its_feature_gate()
    {
        using var f = await SiteAsync(signIn: true);
        const string unknown = "123456789";

        // A guest: search.live-lookup is for signed-in visitors by default, so there is no row (and no sign-in line for it).
        var guest = await GetAsync(f, "/intel/suggest?q=" + unknown);
        Assert.DoesNotContain("href=\"/players/" + unknown + "\"", guest);

        var user = await SignedInAsync(f);
        var live = await (await user.GetAsync("/intel/suggest?q=" + unknown)).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/players/" + unknown + "\"", live);
        Assert.Contains("Not in our records yet. Look up ID " + unknown + " live", live);
        Assert.Contains("k-badge", live);

        // A stored player is its own row, not a live one.
        var stored = await (await user.GetAsync("/intel/suggest?q=" + Kungfu)).Content.ReadAsStringAsync();
        Assert.Contains("KungfuQwerty", stored);
        Assert.DoesNotContain("Look up ID", stored);

        await SetAsync(f, "search.live_lookup_enabled", "false");
        Assert.DoesNotContain("Look up ID", await (await user.GetAsync("/intel/suggest?q=" + unknown)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_removed_player_never_appears_and_a_live_lookup_of_their_id_is_refused()
    {
        using var f = await SiteAsync(signIn: true);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        // KungfuQwerty is stored (and indexed); the removal list is checked when the index is read.
        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES (@id, UTC_TIMESTAMP(6))", new { id = Kungfu });
        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('123456789', UTC_TIMESTAMP(6))");
        await DropRemovalCacheAsync(f);

        foreach (var url in new[] { "/intel/suggest?q=ungfu", "/intel?q=ungfu", "/intel?type=players&kid=1241", "/intel/suggest?q=" + Kungfu })
        {
            var html = await GetAsync(f, url);
            Assert.DoesNotContain("/players/" + Kungfu, html);
            Assert.DoesNotContain("KungfuQwerty", html);
        }

        var user = await SignedInAsync(f);
        var removed = await (await user.GetAsync("/intel/suggest?q=123456789")).Content.ReadAsStringAsync();
        Assert.Contains("This player asked to be removed.", removed);
        Assert.DoesNotContain("href=\"/players/123456789\"", removed);
    }

    // ---- gates ----

    [Fact]
    public async Task The_search_page_follows_its_feature_key()
    {
        using var f = await SiteAsync();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("intel.search", "off");

        await GetAsync(f, "/intel", 404);
        await GetAsync(f, "/intel/suggest?q=ungfu", 404);
    }

    [Fact]
    public async Task A_closed_type_has_no_chip_and_a_sign_in_type_keeps_its_chip()
    {
        using var f = await SiteAsync();
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("alliance.lookup", "off");
        await access.SaveAsync("player.lookup", "signed-in");

        var html = await GetAsync(f, "/intel?q=nam");
        Assert.DoesNotContain("value=\"alliances\"", html);
        Assert.Contains("value=\"players\"", html);
        Assert.Contains("data-search-signin=\"players\"", html);
    }

    // ---- recents ----

    [Fact]
    public async Task A_signed_in_visitor_keeps_recent_searches_with_the_label_read_from_the_index()
    {
        using var f = await SiteAsync(signIn: true);
        var user = await SignedInAsync(f);

        var res = await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "player", ["ref_key"] = Kungfu });
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        // A made-up reference or kind is refused; the client never supplies a label.
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "player", ["ref_key"] = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "page", ["ref_key"] = "1" })).StatusCode);
        await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "alliance", ["ref_key"] = "1241/NAM" });

        var page = await (await user.GetAsync("/intel")).Content.ReadAsStringAsync();
        Assert.Contains("data-intel-recents-list", page);
        Assert.Contains("KungfuQwerty", page);
        Assert.Contains("href=\"/alliances/1241/NAM\"", page);

        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal("KungfuQwerty", await db.ExecuteScalarAsync<string>("SELECT label FROM user_recent_search WHERE ref_key = @k", new { k = Kungfu }));

        // Remove one, then clear all.
        await user.PostFormAsync("/intel", "/intel/recent/remove", new() { ["kind"] = "player", ["ref_key"] = Kungfu });
        Assert.DoesNotContain("KungfuQwerty", await (await user.GetAsync("/intel")).Content.ReadAsStringAsync());
        await user.PostFormAsync("/intel", "/intel/recent/clear");
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_recent_search"));
    }

    [Fact]
    public async Task A_recent_of_a_player_who_asked_to_be_removed_is_dropped_and_deleted_when_seen()
    {
        using var f = await SiteAsync(signIn: true);
        var user = await SignedInAsync(f);
        await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "player", ["ref_key"] = Kungfu });
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(1, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_recent_search"));

        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES (@id, UTC_TIMESTAMP(6))", new { id = Kungfu });
        await DropRemovalCacheAsync(f);
        var page = await (await user.GetAsync("/intel")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("KungfuQwerty", page);
        Assert.Equal(0, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM user_recent_search"));
    }

    [Fact]
    public async Task Recents_are_trimmed_to_the_setting_and_can_be_turned_off()
    {
        using var f = await SiteAsync(signIn: true);
        await SetAsync(f, "search.recents_max", "2");
        var user = await SignedInAsync(f);
        foreach (var kid in new[] { "1", "2", "3" })
            await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "kingdom", ["ref_key"] = kid });
        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(["2", "3"], (await db.QueryAsync<string>("SELECT ref_key FROM user_recent_search ORDER BY ref_key")).ToArray());

        await SetAsync(f, "search.recents_max", "0");
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostFormAsync("/intel", "/intel/recent", new() { ["kind"] = "kingdom", ["ref_key"] = "4" })).StatusCode);
    }

    [Fact]
    public async Task A_signed_out_visitors_references_are_labelled_by_the_server_and_checked_against_the_removal_list()
    {
        using var f = await SiteAsync();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES (@id, UTC_TIMESTAMP(6))", new { id = Vague });
        await DropRemovalCacheAsync(f);

        var html = await GetAsync(f, $"/intel/recents?r=player:{Kungfu},player:{Vague},player:abc,alliance:1241/NAM,page:1,kingdom:240");

        Assert.Contains("KungfuQwerty", html);
        Assert.Contains("href=\"/alliances/1241/NAM\"", html);
        Assert.Contains("href=\"/kingdoms/240\"", html);
        Assert.DoesNotContain(Vague, html);
        Assert.DoesNotContain("player:abc", html);
        // The script forgets what the server did not keep.
        Assert.Contains($"data-recent-refs=\"player:{Kungfu},alliance:1241/NAM,kingdom:240\"", html);
    }

    [Fact]
    public async Task Recents_write_needs_the_antiforgery_token()
    {
        using var f = await SiteAsync(signIn: true);
        var user = await SignedInAsync(f);

        var res = await user.PostAsync("/intel/recent", new() { ["kind"] = "player", ["ref_key"] = Kungfu });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
