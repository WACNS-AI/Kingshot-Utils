using System.Globalization;
using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary>
/// /kvk/{kid}/opponent on a real site (throwaway test database, fake MightPulse): the sign-in gate, the sections, the shield grant (column and
/// who to hit only with it, a locked panel without it, nothing when the feature is off), opted-out players, the bye state, and the menu row.
/// </summary>
public sealed class KvkDossierPageTests
{
    private const int Kid = 1241;
    private const string Url = "/kvk/1241/opponent";

    private static FakeMightPulseClient Fake()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        return fake;
    }

    private static SiteFactory NewFactory(FakeMightPulseClient? fake = null) =>
        TestSignInStartupFilter.UseTestSignIn(
            new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake ?? Fake()))
        );

    private static async Task<UserSession> SignInAsync(SiteFactory f) =>
        await UserSession.SignedInAsync(f, Id("Google", "dossier", name: "Dossier user"));

    private static Task SetAudience(SiteFactory f, string key, string audience) =>
        f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(key, audience);

    private static async Task<string> HtmlAsync(UserSession s, string url = Url)
    {
        var res = await s.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    /// <summary>The governor IDs of the first rows of the fixture's power board.</summary>
    private static IReadOnlyList<string> BoardIds() =>
        TestFixtures
            .Load<KingdomDetailDto>("kingdom_boards.json")
            .Boards!.First(b => b.Key == "personal_power")
            .Rows!.OrderBy(r => r.Rank)
            .Select(r => r.GovernorId!.Value.ToString(CultureInfo.InvariantCulture))
            .ToList();

    /// <summary>A stored player copy, <paramref name="ageMinutes"/> old, with a shield ending in <paramref name="shieldHours"/> (null for none).</summary>
    private static Task StoreAsync(SiteFactory f, string gid, int ageMinutes, double? shieldHours = null, int tc = 30)
    {
        var now = DateTimeOffset.UtcNow;
        var dto = new PlayerDto
        {
            GovernorId = long.Parse(gid, CultureInfo.InvariantCulture),
            Player = new PlayerBaseDto
            {
                GovernorId = long.Parse(gid, CultureInfo.InvariantCulture),
                Kid = Kid,
                Power = 1_000_000,
                TownCenterLevel = tc,
                ShieldEndtime = shieldHours is { } h ? now.AddHours(h).ToUnixTimeSeconds() : null,
            },
        };
        var copy = new StoredCopy(
            new PlayerResource(gid, PlayerIdType.GovernorId).Key,
            JsonSerializer.Serialize(dto, MightPulseJson.Options),
            MightPulseStatus.Ok,
            now,
            ageMinutes * 60,
            null,
            null
        );
        return f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(copy);
    }

    [Fact]
    public async Task A_guest_gets_the_sign_in_notice_and_no_dossier()
    {
        using var f = NewFactory();
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var res = await client.GetAsync(Url);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.DoesNotContain("data-dossier=", html);
    }

    [Fact]
    public async Task A_signed_in_visitor_sees_every_section_with_the_opponent_named()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);

        var res = await s.GetAsync(Url);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("noindex", string.Join(",", res.Headers.GetValues("X-Robots-Tag")));
        Assert.Contains("Dossier: Kingdom 1305", html);
        foreach (var section in new[] { "growth", "players", "alliances", "composition", "head-to-head" })
            Assert.Contains($"data-dossier=\"{section}\"", html);
        Assert.Contains("data-alliance=\"NAM\"", html);
        Assert.Contains("href=\"/players/" + BoardIds()[0] + "\"", html);
        Assert.Contains("class=\"k-ring\"", html);
    }

    [Fact]
    public async Task Concentration_is_a_share_of_governor_power()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        var k = TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json");
        var top10 = k.Boards!.First(b => b.Key == "personal_power").Rows!.OrderByDescending(r => r.Score).Take(10).Sum(r => r.Score);
        var pct = Math.Round(top10 * 100.0 / k.Kingdom!.GovPower!.Value, 1).ToString("0.#", CultureInfo.InvariantCulture);

        var html = await HtmlAsync(s);

        Assert.Contains($"Top 10 players hold {pct}%", html);
    }

    [Fact]
    public async Task The_growth_window_reads_stored_history_beyond_thirty_days()
    {
        using var f = NewFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var kid in new[] { 1241, 1305 })
            for (var i = 0; i <= 60; i++)
                await db.ExecuteAsync(
                    "INSERT INTO kingdom_snapshots (kid, day, power, player_count, data_utc) VALUES (@kid, @day, @power, 100, UTC_TIMESTAMP(6))",
                    new { kid, day = today.AddDays(-i).ToDateTime(TimeOnly.MinValue), power = 1_000_000L + (kid == 1305 ? 2000L : 1000L) * (60 - i) }
                );
        await f.Services.GetRequiredService<Kingshot_Utils.Settings.ISettings>().SetAsync("kvk.dossier.growth_days", "60", null);
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.Contains("Growth, last 60 days", html);
        Assert.Contains("data-growth=\"theyfaster\"", html);
    }

    [Fact]
    public async Task With_the_shield_grant_fresh_copies_confirm_targets_and_shields_exclude_them()
    {
        using var f = NewFactory();
        var ids = BoardIds();
        await StoreAsync(f, ids[0], ageMinutes: 5); // no shield, fresh: a target
        await StoreAsync(f, ids[1], ageMinutes: 5, shieldHours: 3); // shielded: excluded
        await StoreAsync(f, ids[2], ageMinutes: 600); // too old: unconfirmed
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.Contains("data-dossier=\"targets\"", html);
        Assert.Contains($"data-target=\"{ids[0]}\"", html);
        Assert.DoesNotContain($"data-target=\"{ids[1]}\"", html);
        Assert.DoesNotContain($"data-target=\"{ids[2]}\"", html);
        Assert.Contains("data-targets-unconfirmed", html);
        Assert.Contains("data-shield=\"shield\"", html); // the shield column of the top players table
    }

    [Fact]
    public async Task Without_the_grant_there_is_no_shield_anywhere_and_who_to_hit_is_locked()
    {
        using var f = NewFactory();
        await StoreAsync(f, BoardIds()[0], ageMinutes: 5, shieldHours: 3);
        await SetAudience(f, "kvk.shield-status", "verified");
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.Contains("data-targets-locked", html);
        Assert.Matches("data-feature-gate=\"(?:link|verify)\"", html);
        Assert.DoesNotContain("data-shield=", html);
        Assert.DoesNotContain("data-target=", html);
        Assert.DoesNotContain("Shield · ends in", html);
    }

    [Fact]
    public async Task With_shield_status_off_the_who_to_hit_panel_is_not_drawn()
    {
        using var f = NewFactory();
        await SetAudience(f, "kvk.shield-status", "off");
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.DoesNotContain("data-dossier=\"targets\"", html);
        Assert.DoesNotContain("data-shield=", html);
    }

    [Fact]
    public async Task An_opted_out_player_is_masked_on_the_board_and_never_a_target()
    {
        using var f = NewFactory();
        var gid = BoardIds()[0];
        // On the list before anything reads it (each node trusts its copy of the list for a minute).
        await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES (@gid, UTC_TIMESTAMP(6))", new { gid });
        await StoreAsync(f, BoardIds()[1], ageMinutes: 5);
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.Contains("data-removed-player", html);
        Assert.DoesNotContain("href=\"/players/" + gid + "\"", html);
        Assert.DoesNotContain($"data-target=\"{gid}\"", html);
        Assert.Contains($"data-target=\"{BoardIds()[1]}\"", html);
    }

    [Fact]
    public async Task A_kingdom_on_a_bye_says_it_has_no_opponent()
    {
        var fake = Fake();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json") with { Bye = true, Opponent = null });
        using var f = NewFactory(fake);
        var s = await SignInAsync(f);

        var html = await HtmlAsync(s);

        Assert.Contains("data-dossier-bye", html);
        Assert.Contains("Kingdom 1241 has no opponent this season.", html);
    }

    [Fact]
    public async Task Turned_off_the_dossier_is_not_found_and_the_matchup_page_drops_its_link()
    {
        using var f = NewFactory();
        var s = await SignInAsync(f);
        Assert.Contains("href=\"/kvk/1241/opponent\"", await HtmlAsync(s, "/kvk/1241"));

        await SetAudience(f, "kvk.dossier", "off");

        Assert.Equal(HttpStatusCode.NotFound, (await s.GetAsync(Url)).StatusCode);
        Assert.DoesNotContain("href=\"/kvk/1241/opponent\"", await HtmlAsync(s, "/kvk/1241"));
    }

    [Fact]
    public async Task The_menu_row_goes_to_the_visitors_kingdom_dossier()
    {
        using var f = NewFactory();
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await client.GetAsync("/kvk/1241"); // remembers the kingdom

        var res = await client.GetAsync("/kvk/opponent");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/kvk", res.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public void The_menu_marks_the_dossier_under_KvK()
    {
        Assert.Equal(new NavActive(SiteNavigation.KvkTab, "kvk.opponent"), SiteNavigation.Resolve("/kvk/1241/opponent"));
        Assert.Equal(new NavActive(SiteNavigation.KvkTab, "kvk.opponent"), SiteNavigation.Resolve("/kvk/opponent"));
        Assert.Contains(
            SiteNavigation.Build(new HashSet<string>()).Single(t => t.Id == SiteNavigation.KvkTab).Links,
            l => l.Key == "kvk.opponent"
        );
        Assert.DoesNotContain(
            SiteNavigation.Build(new HashSet<string> { "kvk.opponent" }).Single(t => t.Id == SiteNavigation.KvkTab).Links,
            l => l.Key == "kvk.opponent"
        );
    }
}
