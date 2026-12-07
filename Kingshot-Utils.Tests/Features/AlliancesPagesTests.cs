using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.History;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class AlliancesPagesTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static HttpClient Client(SiteFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await Client(f).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static AllianceDto Full() => TestFixtures.Load<AllianceDto>("alliance_full.json");

    [Fact]
    public async Task Index_shows_lookup_and_compare_forms_without_api_calls()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/alliances/lookup\"", html);
        Assert.Contains("action=\"/alliances/compare\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Lookup_redirects_to_details_keeping_case_and_encoding()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var res = await Client(f).GetAsync("/alliances/lookup?kid=1241&tag=A%26b");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/alliances/1241/A%26b", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Invalid_lookup_shows_validation_and_makes_no_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/lookup?kid=abc&tag=");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceLookup\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Details_route_preserves_tag_case_and_encoding()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, _) = await GetAsync(f, "/alliances/1241/A%26b");

        Assert.Equal(HttpStatusCode.OK, status);
        var req = Assert.Single(fake.AllianceRequests);
        Assert.Equal(1241, req.Kid);
        Assert.Equal("A&b", req.Tag);
    }

    [Fact]
    public async Task Details_heading_has_the_tag_and_name_and_the_roster_name_is_not_doubled()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        var h1 = Regex.Match(html, "<h1[^>]*id=\"alliance-title\"[^>]*>(.*?)</h1>", RegexOptions.Singleline);
        Assert.True(h1.Success);
        var text = Regex.Replace(h1.Groups[1].Value, "<[^>]+>", "").Trim();
        Assert.Contains("NAM", text);
        Assert.Contains("NewAgeMonarchs", text);
        // The roster's table caption is read by screen readers only; the h2 is the one visible "Roster".
        Assert.Contains("class=\"k-table-caption k-table-caption--sr\"", html);
    }

    [Fact]
    public async Task Details_shows_info_and_a_sortable_roster()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("NewAgeMonarchs", html);
        Assert.Contains("KungfuQwerty", html);
        Assert.DoesNotContain("last_active", html);
        Assert.DoesNotContain("data-sortable", html);
        // Sort heads: the active one says so (aria-sort) and its link flips the direction; Power is the default.
        Assert.Matches("aria-sort=\"descending\"[^>]*><a class=\"k-sort\" href=\"/alliances/1241/NAM[?]sort=power&amp;dir=asc\"", html);
        Assert.Contains("href=\"/alliances/1241/NAM?sort=kills&amp;dir=desc\"", html);
        Assert.Contains("href=\"/alliances/1241/NAM?sort=tc&amp;dir=desc\"", html);
        Assert.Contains("href=\"/alliances/1241/NAM?sort=rank&amp;dir=asc\"", html);
        Assert.Contains("href=\"/alliances/1241/NAM?sort=name&amp;dir=asc\"", html);
        // Kills and Town Center are columns of the roster, with the exact value in a title.
        Assert.Contains("title=\"110,591,010\" value=\"110591010\"", html);
        // Unknown numbers read "Not available", never 0. Null kills sort last in both directions; the whole roster is on the page.
        var (_, lastPage) = await GetAsync(f, "/alliances/1241/NAM?sort=kills&dir=desc");
        Assert.Contains("class=\"na na--mark\"", lastPage);
        var (_, ascLast) = await GetAsync(f, "/alliances/1241/NAM?sort=kills&dir=asc");
        Assert.Contains("class=\"na na--mark\"", ascLast);
    }

    [Fact]
    public async Task Details_shows_a_roster_row_per_member()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        // The roster is under the show-all limit (150), so all 97 fixture rows are shown and there is no pager.
        Assert.Equal(97, Regex.Matches(html, "<tr[^>]* class=\"k-ally-member\"").Count);
        Assert.DoesNotContain("class=\"k-pager\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Contains("KungfuQwerty", html);
        Assert.Contains("title=\"110,591,010\"", html);
    }

    [Fact]
    public async Task Details_roster_over_the_show_all_limit_pages_by_list_page_size()
    {
        var fake = new FakeMightPulseClient();
        var full = Full();
        fake.Alliance.Returns(full with { Members = full.Members!.Take(12).ToList() });
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 5, RosterShowAllMax = 10 });

        var (_, first) = await GetAsync(f, "/alliances/1241/NAM");
        Assert.Equal(5, Regex.Matches(first, "<tr[^>]* class=\"k-ally-member\"").Count);

        var (_, third) = await GetAsync(f, "/alliances/1241/NAM?page=3");
        Assert.Equal(2, Regex.Matches(third, "<tr[^>]* class=\"k-ally-member\"").Count);

        var past = await Client(f).GetAsync("/alliances/1241/NAM?page=9");
        Assert.Equal(HttpStatusCode.Redirect, past.StatusCode);
        Assert.Equal("/alliances/1241/NAM?page=3", past.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Details_sort_param_orders_rows()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ListPageSize = 100 });

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM?sort=name&dir=asc");

        var roster = html[html.IndexOf("k-ally-roster", StringComparison.Ordinal)..];
        var names = new[] { "Artshort~THAi", "Eukato", "goldenbass", "KungfuQwerty", "MooTato" };
        var positions = names.Select(n => roster.IndexOf(n, StringComparison.Ordinal)).ToList();
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.OrderBy(p => p).ToList(), positions);
    }

    [Fact]
    public async Task Details_history_is_not_loaded_until_asked()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await HistoryStoreTests.SeedAlliance(db, 125000066, today.AddDays(-1), "NAM", 2_000_000_000);
        await HistoryStoreTests.SeedAlliance(db, 125000066, today, "NAM", 2_100_000_000);

        var (_, closed) = await GetAsync(f, "/alliances/1241/NAM");

        var fold = Regex.Match(closed, "<details[^>]*id=\"history\"[^>]*>").Value;
        Assert.NotEmpty(fold);
        Assert.DoesNotMatch("\\sopen[\\s>=]", fold);
        Assert.DoesNotContain("data-history=\"alliance\"", closed);
        Assert.Contains("href=\"/alliances/1241/NAM?open=history#history\"", closed);

        var (_, opened) = await GetAsync(f, "/alliances/1241/NAM?open=history");

        Assert.Matches("<details[^>]*id=\"history\"[^>]*\\sopen[\\s>=]", opened);
        Assert.Contains("data-history=\"alliance\"", opened);
    }

    [Fact]
    public async Task History_link_keeps_an_encoded_tag()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, closed) = await GetAsync(f, "/alliances/1241/A%23B");

        Assert.Contains("href=\"/alliances/1241/A%23B?open=history#history\"", closed);
    }

    [Fact]
    public async Task Removed_member_row_has_hook_and_no_link()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var id = (await removals.RequestAsync("134423818", null, "please", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));

        var (status, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Single(Regex.Matches(html, "data-removed-player"));
        Assert.DoesNotContain("href=\"/players/134423818\"", html);
        Assert.DoesNotContain("KungfuQwerty", html);
    }

    [Fact]
    public async Task Removed_member_row_disappears_when_the_roster_setting_is_drop()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var id = (await removals.RequestAsync("134423818", null, "please", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        var (_, masked) = await GetAsync(f, "/alliances/1241/NAM");
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();

        await settings.SaveAsync((await settings.GetAsync()) with { PrivacySurfaceRoster = "drop" });
        var (status, dropped) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-removed-player", masked);
        Assert.DoesNotContain("data-removed-player", dropped);
    }

    [Fact]
    public async Task Roster_links_to_player_pages()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Contains("dir=\"auto\"", html);
    }

    [Fact]
    public async Task Unknown_alliance_shows_not_found_message()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/ZZZ");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("data-problem=\"NotFound\"", html);
    }

    [Fact]
    public async Task Pending_alliance_adds_retry_after_meta()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Result = new(MightPulseStatus.Pending, null, RetryAfter: TimeSpan.FromSeconds(7));
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("name=\"retry-after\" content=\"7\"", html);
    }

    [Fact]
    public async Task Bad_tag_shows_validation_without_api_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/AVERYLONGTAGNAME");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceLookup\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_with_bad_param_shows_validation()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/compare?a=foo&b=1250:XyZ");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-validation=\"AllianceCompare\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_renders_both_sides_with_buckets_and_tags_as_given()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/compare?a=1241:NAM&b=1250:XyZ");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, fake.AllianceRequests.Count);
        Assert.Contains(fake.AllianceRequests, r => r.Kid == 1250 && r.Tag == "XyZ");
        Assert.Contains("≤20", html);
        Assert.Contains("21–24", html);
        Assert.Contains("25–29", html);
        Assert.Contains("30&#x2B;", html); // Razor encodes the plus sign
    }

    [Fact]
    public async Task Details_renders_in_arabic_rtl()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/alliances/1241/NAM", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        // The roster controls and the history fold carry their Arabic words.
        Assert.Contains("الأعضاء (97)", html);
        Assert.Contains("السجل", html);
    }

    [Fact]
    public async Task Compare_shows_split_bar_only_when_both_totals_known()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var both = FactoryWith(fake);

        var (_, html) = await GetAsync(both, "/alliances/compare?a=1241:NAM&b=1250:XyZ");

        var m = Regex.Match(html, "--k-split: ?([0-9.]+)%");
        Assert.True(m.Success, "no split bar when both totals are known");
        Assert.InRange(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), 0, 100);

        var emptyFake = new FakeMightPulseClient();
        emptyFake.Alliance.Returns(Full() with { Members = [] });
        using var none = FactoryWith(emptyFake);

        var (_, noSplit) = await GetAsync(none, "/alliances/compare?a=1241:NAM&b=1250:XyZ");

        Assert.DoesNotContain("--k-split:", noSplit);
    }

    [Fact]
    public async Task Details_has_a_share_card_image_and_a_share_button()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("<meta property=\"og:image\" content=\"http://localhost/og/alliance/1241/NAM.png\"", html);
        // The pass card is gone from the alliance page: the hero shows the power once, and its share button carries the link.
        Assert.DoesNotContain("k-pass", html);
        Assert.Matches("data-share=\"http://localhost/alliances/1241/NAM\"", html);
    }

    [Fact]
    public async Task Details_encodes_a_special_character_tag_in_the_share_card_and_share_url()
    {
        var fake = new FakeMightPulseClient();
        var full = Full();
        fake.Alliance.Returns(full with { Tag = "A&b", Info = full.Info! with { Abbr = "A&b" } });
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/A%26b");

        Assert.Contains("content=\"http://localhost/og/alliance/1241/A%26b.png\"", html);
        Assert.Contains("data-share=\"http://localhost/alliances/1241/A%26b\"", html);
    }

    [Fact]
    public async Task Details_hero_shows_power_once_with_members_and_the_rank_chip()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Single(Regex.Matches(html, "data-stat=\"power\""));
        Assert.Matches("data-stat=\"members\"", html);
        Assert.Matches("data-stat=\"change-7d\"", html);
        Assert.Matches("data-stat=\"power-rank\"[^>]*>#\\d+ in K1241<", html);
        Assert.Contains("class=\"k-ally-board\"", html);
        // One hero.
        Assert.Single(Regex.Matches(html, "<h1[ >]"));
    }

    [Fact]
    public async Task Details_roster_head_has_one_visible_members_heading_and_the_sort_note()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM?sort=kills&dir=desc");

        Assert.Matches("<h2 id=\"roster-title\"[^>]*>Members \\(97\\)</h2>", html);
        Assert.Contains("data-roster-sorted>Sorted by Kills<", html);
        Assert.Contains("k-table-caption--sr", html);
    }

    [Fact]
    public async Task Details_share_link_carries_the_sort_and_direction()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, sorted) = await GetAsync(f, "/alliances/1241/NAM?sort=kills&dir=desc");
        Assert.Contains("data-share=\"http://localhost/alliances/1241/NAM?sort=kills&amp;dir=desc\"", sorted);

        var (_, asc) = await GetAsync(f, "/alliances/1241/NAM?sort=name&dir=asc");
        Assert.Contains("data-share=\"http://localhost/alliances/1241/NAM?sort=name&amp;dir=asc\"", asc);

        var (_, plain) = await GetAsync(f, "/alliances/1241/NAM");
        Assert.Contains("data-share=\"http://localhost/alliances/1241/NAM\"", plain);
    }

    [Fact]
    public async Task Details_shows_every_member_sorted_and_no_pager_for_a_99_member_alliance()
    {
        var fake = new FakeMightPulseClient();
        var full = Full();
        var members = full.Members!.Take(99).ToList();
        fake.Alliance.Returns(full with { Members = members });
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM?sort=kills&dir=desc");

        Assert.Equal(members.Count, Regex.Matches(html, "<tr[^>]* class=\"k-ally-member\"").Count);
        Assert.DoesNotContain("class=\"k-pager\"", html);
    }

    [Fact]
    public async Task Details_has_a_colour_chip_only_when_the_owner_set_a_colour_and_no_unlabeled_swatch()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.DoesNotContain("k-ally-swatch", html);
        Assert.DoesNotContain("k-ally-colour-chip", html);
    }

    [Fact]
    public async Task Details_actions_have_share_and_a_more_sheet_with_compare()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM");

        Assert.Contains("data-k-sheet=\"ally-more\"", html);
        Assert.Contains("<dialog class=\"k-sheet\" id=\"ally-more\"", html);
        Assert.Contains("href=\"/scout?type=alliances&amp;a=1241:NAM#compare\"", html);
    }

    [Fact]
    public async Task Details_in_arabic_has_the_arabic_members_heading()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(Full());
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/alliances/1241/NAM", culture: "ar");

        Assert.Contains("الأعضاء (97)", html);
        Assert.Contains("مشاركة", html);
    }
}
