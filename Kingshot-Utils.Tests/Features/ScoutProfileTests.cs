using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Tests.History;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The scout pages of batch 3: the profile hero, folded heroes, gates, history on request, compare and removed.</summary>
public class ScoutProfileTests
{
    private const string Profile = "/players/183828662";
    private const string Uid = "45100435"; // player_full.json
    private const int HeroCount = 5; // player_full.json

    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static FakeMightPulseClient FullFake()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        return fake;
    }

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url)
    {
        using var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var res = await client.GetAsync(url);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static string OpeningTag(string html, string marker)
    {
        var m = Regex.Match(html, "<details[^>]*" + marker + "[^>]*>");
        Assert.True(m.Success, $"no details element with {marker}");
        return m.Value;
    }

    [Fact]
    public async Task Profile_names_its_share_image_and_the_pass_hero_parts_for_the_transition()
    {
        using var f = FactoryWith(FullFake());

        var (status, html) = await GetAsync(f, Profile);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Matches("og:image\" content=\"[^\"]*/og/player/183828662[.]png", html);
        Assert.Contains("view-transition-name:k-hero-player-183828662-a", html);
        Assert.Contains("view-transition-name:k-hero-player-183828662-n", html);
    }

    [Fact]
    public async Task Profile_names_the_kingdom_ranks_once_and_wraps_the_footer_brand_in_bdi()
    {
        using var f = FactoryWith(FullFake());

        var (_, html) = await GetAsync(f, Profile);

        // The ranks card's caption is its title; the section carries no second visible heading.
        Assert.Equal(1, Regex.Matches(html, @">\s*Kingdom ranks\s*<").Count);
        Assert.DoesNotContain("id=\"ranks-title\"", html);
        Assert.Contains("<bdi dir=\"ltr\" class=\"k-nowrap\">Century Games</bdi>.", html);
    }

    [Fact]
    public async Task Profile_hero_shows_headline_stats_and_keeps_hooks()
    {
        using var f = FactoryWith(FullFake());

        var (status, html) = await GetAsync(f, Profile);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("k-player-hero", html);
        Assert.Contains("data-stat=\"power\"", html);
        Assert.Contains("data-stat=\"kills\"", html);
        Assert.Contains("data-stat=\"town-center\"", html);
        Assert.Contains("data-stat=\"vip\"", html);
        Assert.Contains("class=\"k-player-stat-grid", html);
        Assert.Contains("data-copy=\"183828662\"", html); // the id with its copy button
    }

    [Fact]
    public async Task Profile_heroes_are_folded_per_hero_and_closed()
    {
        using var f = FactoryWith(FullFake());

        var (_, html) = await GetAsync(f, Profile);

        Assert.Equal(HeroCount, Regex.Count(html, "<details class=\"k-fold k-hero-row"));
        Assert.DoesNotMatch("k-hero-row[^>]*\\sopen", html);
        Assert.DoesNotMatch("\\sopen[\\s>]", OpeningTag(html, "id=\"heroes\""));
        Assert.Contains("Long Fei", html); // the names stay in the HTML, inside the closed rows
    }

    [Fact]
    public async Task Profile_hides_gated_heroes_before_the_view()
    {
        using var f = FactoryWith(FullFake());
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.heroes-gear", "off");

        var (_, html) = await GetAsync(f, Profile);

        Assert.DoesNotContain("Long Fei", html);
        Assert.DoesNotContain("k-hero-row", html);
        Assert.DoesNotContain("id=\"heroes\"", html);
    }

    [Fact]
    public async Task Profile_hides_coordinates_from_visitors_when_location_is_restricted()
    {
        using var f = FactoryWith(FullFake());
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.location", "everyone");
        var (_, open) = await GetAsync(f, Profile);
        Assert.Contains("X 470", open); // control: a guest sees the coordinates while the location is open

        await access.SaveAsync("player.location", "signed-in");
        var (_, html) = await GetAsync(f, Profile);

        Assert.DoesNotContain("X 470", html);
        Assert.Contains("data-feature-gate=\"signin\"", html);
    }

    [Fact]
    public async Task Profile_shows_shield_status_with_its_data_time_only_to_a_visitor_the_key_allows()
    {
        var fake = new FakeMightPulseClient();
        var dto = TestFixtures.Load<PlayerDto>("player_full.json");
        var ends = DateTimeOffset.UtcNow.AddHours(3);
        fake.Player.Returns(dto with { CachedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Player = dto.Player! with { ShieldEndtime = ends.ToUnixTimeSeconds() } });
        using var f = FactoryWith(fake);
        var access = f.Services.GetRequiredService<FeatureAccessStore>();

        await access.SaveAsync("player.shield-burn", "everyone");
        var (_, open) = await GetAsync(f, Profile);
        Assert.Contains("data-shield-state=\"active\"", open);
        Assert.Contains("data-shield-asof", open);
        Assert.Contains(ends.UtcDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), open);

        await access.SaveAsync("player.shield-burn", "signed-in");
        var (_, gated) = await GetAsync(f, Profile);
        Assert.DoesNotContain("data-shield-state", gated);
        Assert.DoesNotContain(ends.UtcDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture), gated);
        Assert.DoesNotContain(ends.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), gated);
    }

    [Fact]
    public async Task Profile_shows_the_history_chart_with_its_range_chips_only_to_a_visitor_history_allows()
    {
        using var f = FactoryWith(FullFake());
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync(HistoryFeatures.View, Audiences.Everyone);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        for (var i = 8; i >= 0; i--)
            await HistoryStoreTests.SeedPlayer(db, long.Parse(Uid), today.AddDays(-i), 1_000_000_000 + (8 - i) * 1_000_000L, gid: 183828662, name: i > 4 ? "OldName" : "ManOfSteel");

        var (_, html) = await GetAsync(f, Profile);
        Assert.Contains("data-player-history", html);
        Assert.Contains("k-ichart", html);
        Assert.Contains("metric=power&amp;range=", html);
        Assert.Contains("data-player-aka", html);
        Assert.Contains("OldName", html);

        // The chart's own links change the metric and range, and the page still answers.
        var (status, ranged) = await GetAsync(f, Profile + "?metric=kills&range=30");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-player-history", ranged);

        await access.SaveAsync(HistoryFeatures.View, Audiences.Owner);
        var (_, hidden) = await GetAsync(f, Profile);
        Assert.DoesNotContain("data-player-history", hidden);
        Assert.DoesNotContain("data-player-aka", hidden);
    }

    [Fact]
    public async Task Profile_without_any_stored_history_says_so_and_still_renders_the_rest()
    {
        using var f = FactoryWith(FullFake());

        var (status, html) = await GetAsync(f, Profile);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-player-history", html);
        Assert.Contains("data-feed=\"empty\"", html);
        Assert.Contains("data-player-badges", html);
        Assert.Contains("data-player-lineup", html);
    }

    [Fact]
    public async Task The_change_feed_page_answers_for_a_known_player_and_sends_an_unknown_one_back_to_the_profile()
    {
        using var f = FactoryWith(FullFake());
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await HistoryStoreTests.SeedPlayer(db, long.Parse(Uid), DateOnly.FromDateTime(DateTime.UtcNow), 1_000_000_000, gid: 183828662, name: "ManOfSteel");

        var (status, html) = await GetAsync(f, Profile + "/changes");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-player-changes", html);

        var client = f.CreateClient(new() { AllowAutoRedirect = false });
        var missing = await client.GetAsync("/players/not-an-id/changes");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Player_compare_summary_shows_totals()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Returns(TestFixtures.Load<PlayersBatchDto>("players_batch.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/players/compare?ids=134423818,182042648%0A177028650");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, fake.PlayersBatch.Calls);
        Assert.Contains("k-compare-hero", html);
        Assert.Contains("data-stat=\"total-power\"", html);
        Assert.Contains("data-sortable", html);
        Assert.Contains("1,986,521,597", html);
    }

    [Fact]
    public async Task Removed_profile_is_410_with_hook()
    {
        var fake = FullFake();
        using var f = FactoryWith(fake);
        var removals = f.Services.GetRequiredService<PlayerRemovals>();
        var id = (await removals.RequestAsync("183828662", null, "please", null, CancellationToken.None)).RequestId;
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));

        var (status, html) = await GetAsync(f, Profile);

        Assert.Equal(HttpStatusCode.Gone, status);
        Assert.Contains("data-player-removed", html);
        Assert.Contains("class=\"k-topbar\"", html);
        Assert.Contains("k-status", html);
        Assert.Equal(0, fake.TotalCalls);
    }
}
