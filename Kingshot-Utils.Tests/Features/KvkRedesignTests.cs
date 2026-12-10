using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KvkRedesignTests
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

    private static Task SetAudience(SiteFactory f, string key, string audience) =>
        f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(key, audience);

    private static FakeMightPulseClient KvkFake()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        fake.Kingdom.Returns(
            new KingdomDetailDto
            {
                Kingdom = new KingdomDto
                {
                    Kid = 1241,
                    ActivePlayers = 10,
                    GovPower = 4_000_000,
                    Kills = 900,
                    TroopPower = 300,
                    MigrantScore = 5,
                    MysticTrial = 7,
                },
            }
        );
        return fake;
    }

    private static KvkScoresDto WithDays(params KvkDayScoreDto[] days) =>
        TestFixtures.Load<KvkScoresDto>("kvk_scores.json") with
        {
            Days = days,
        };

    private static int AbsentKid()
    {
        var dto = TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json");
        return Enumerable.Range(1, 9999).First(k => !dto.Matchups!.Any(m => m.Kingdom == k || m.Opponent == k));
    }

    [Fact]
    public async Task Board_is_a_hero_with_a_countdown_and_chips()
    {
        using var f = FactoryWith(KvkFake());

        var (status, html) = await GetAsync(f, "/kvk/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("k-card--hero", html);
        Assert.Contains("k-kvk-split", html);
        Assert.Contains("k-phase", html);
        Assert.Contains("data-reveal=\"count\"", html);
        Assert.Contains("Season 23", html);
        // The header strip (S7-b) carries its own reset countdown above the page: this checks the page itself.
        Assert.DoesNotContain("data-k-countdown", html[html.IndexOf("<main", StringComparison.Ordinal)..]);
    }

    [Fact]
    public async Task In_progress_day_shows_a_live_countdown()
    {
        var fake = KvkFake();
        var ends = DateTimeOffset.UtcNow.AddHours(6).ToUnixTimeSeconds();
        fake.KvkScores.Returns(
            WithDays(
                new KvkDayScoreDto
                {
                    Day = 1,
                    Name = "I",
                    Status = "Ended",
                    KingdomScore = 1,
                    OpponentScore = 2,
                },
                new KvkDayScoreDto
                {
                    Day = 2,
                    Name = "II",
                    Status = "In Progress",
                    KingdomScore = 3,
                    OpponentScore = 2,
                    BeginTs = ends - 86400,
                    EndTs = ends,
                }
            )
        );
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Contains("data-k-countdown", html);
        Assert.Contains("k-kvk-live", html);
        Assert.Contains("aria-current=\"step\"", html);
        Assert.Contains("Prep 2 ends in", html);
        Assert.Contains("data-warband=\"prep\"", html);
    }

    [Fact]
    public async Task Ended_day_shows_its_result_word_and_the_live_day_does_not()
    {
        var fake = KvkFake();
        fake.KvkScores.Returns(
            WithDays(
                new KvkDayScoreDto
                {
                    Day = 1,
                    Name = "I",
                    Status = "Ended",
                    KingdomScore = 5,
                    OpponentScore = 2,
                },
                new KvkDayScoreDto
                {
                    Day = 2,
                    Name = "II",
                    Status = "In Progress",
                    KingdomScore = 3,
                    OpponentScore = 2,
                }
            )
        );
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kvk/1241");

        var ended = Regex.Match(html, "<li class=\"[^\"]*\" data-prep-day=\"1\"[\\s\\S]*?</li>").Value;
        Assert.Contains("k-kvk-result--win", ended);
        var live = Regex.Match(html, "<li class=\"[^\"]*\" data-prep-day=\"2\"[\\s\\S]*?</li>").Value;
        Assert.DoesNotContain("k-kvk-result", live);
    }

    [Fact]
    public async Task Head_to_head_is_an_open_fold()
    {
        using var f = FactoryWith(KvkFake());

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Matches("<details id=\"head-to-head\" class=\"k-fold\" open", html);
    }

    [Fact]
    public async Task Empty_state_for_a_kingdom_with_no_kvk()
    {
        var fake = KvkFake();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        await GetAsync(f, "/kvk/matchups");
        var kid = AbsentKid();

        var (status, html) = await GetAsync(f, $"/kvk/{kid}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("data-kvk-none", html);
        Assert.Contains("k-kvk-empty", html);
        Assert.Contains("data-kvk-draw", html);
        Assert.Contains($"href=\"/kingdoms/{kid}\"", html);
        Assert.Contains("href=\"/kvk/matchups\"", html);
        Assert.Contains("action=\"/kvk/go\"", html);
        Assert.DoesNotContain("data-problem", html);
        Assert.DoesNotContain("Check the ID", html);
    }

    [Fact]
    public async Task Empty_state_without_season_facts_still_stands()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kvk/5");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Contains("data-kvk-none", html);
        Assert.DoesNotContain("data-kvk-draw", html);
    }

    [Fact]
    public async Task Pairings_links_vanish_when_the_gate_is_hidden()
    {
        var fake = KvkFake();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        await GetAsync(f, "/kvk/matchups");
        await SetAudience(f, "kvk.matchups", "off");

        var empty = await GetAsync(f, $"/kvk/{AbsentKid()}");
        var form = await GetAsync(f, "/kvk");

        Assert.Contains("data-kvk-none", empty.Html);
        Assert.DoesNotContain("href=\"/kvk/matchups\"", empty.Html);
        Assert.DoesNotContain("href=\"/kvk/matchups\"", form.Html);
        Assert.DoesNotContain("look through this season", empty.Html);
        Assert.Contains("It may not be in a KvK yet", empty.Html);
    }

    [Fact]
    public async Task Empty_state_points_to_pairings_only_while_the_gate_is_open()
    {
        var fake = KvkFake();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        await GetAsync(f, "/kvk/matchups");

        var (_, html) = await GetAsync(f, $"/kvk/{AbsentKid()}");

        Assert.Contains("data-kvk-none", html);
        Assert.Contains("look through this season", html);
    }

    [Fact]
    public async Task Pairings_links_vanish_on_the_board_when_the_gate_is_hidden()
    {
        using var f = FactoryWith(KvkFake());
        await SetAudience(f, "kvk.matchups", "off");

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Contains("data-block=\"scores\"", html);
        Assert.DoesNotContain("href=\"/kvk/matchups\"", html);
    }

    [Fact]
    public async Task Form_page_is_a_hero_with_the_go_form()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, html) = await GetAsync(f, "/kvk");
        Assert.Contains("k-card--hero", html);
        Assert.Contains("action=\"/kvk/go\"", html);
        Assert.Contains("kvk-go-kid", html);

        var (_, bad) = await GetAsync(f, "/kvk/go?kid=abc");
        Assert.Contains("data-validation=\"KingdomGo\"", bad);
    }

    [Fact]
    public async Task Arabic_board_is_rtl_and_uses_arabic_copy()
    {
        using var f = FactoryWith(KvkFake());

        var (status, html) = await GetAsync(f, "/kvk/1241", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("حرب الممالك", html);
    }

    [Fact]
    public async Task Arabic_empty_state_uses_arabic_copy()
    {
        var fake = KvkFake();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);
        await GetAsync(f, "/kvk/matchups");

        var (_, html) = await GetAsync(f, $"/kvk/{AbsentKid()}", "ar");

        Assert.Contains("لا توجد حرب ممالك مسجلة", html);
    }

    private static FakeMightPulseClient MatchupsFake()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        return fake;
    }

    private static async Task SetListPageSize(SiteFactory f, int size)
    {
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        var current = await settings.GetAsync();
        await settings.SaveAsync(current with { ListPageSize = size });
    }

    private static async Task SetHome(SiteFactory f, int kid)
    {
        var settings = f.Services.GetRequiredService<Kingshot_Utils.Settings.ISiteSettingsService>();
        var current = await settings.GetAsync();
        await settings.SaveAsync(current with { HomeKingdomId = kid });
    }

    [Fact]
    public async Task Pairings_page_shows_only_one_page_of_the_setting_size()
    {
        using var f = FactoryWith(MatchupsFake());
        await SetListPageSize(f, 10);

        var (status, html) = await GetAsync(f, "/kvk/matchups");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(10, Regex.Matches(html, "data-pair=\"").Count);
        Assert.Contains("k-kvk-pairs", html);
        Assert.Contains("k-pager", html);
        Assert.Matches("<nav[^>]*aria-label=", html);
        Assert.Matches("href=\"[^\"]*[?&]page=2\"", html);
    }

    [Fact]
    public async Task Pairings_page_two_continues_and_page_past_the_end_shows_the_last()
    {
        using var f = FactoryWith(MatchupsFake());
        await SetListPageSize(f, 10);

        var (_, page2) = await GetAsync(f, "/kvk/matchups?page=2");
        var firstOnPage2 = Regex.Match(page2, "data-pair=\"(\\d+)\"").Groups[1].Value;
        var (status, last) = await GetAsync(f, "/kvk/matchups?page=99999");

        Assert.Equal("11", firstOnPage2);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-pair=\"", last);
    }

    [Fact]
    public async Task Pairings_filter_keeps_only_that_kingdom_and_offers_to_clear_it()
    {
        using var f = FactoryWith(MatchupsFake());

        var (_, html) = await GetAsync(f, "/kvk/matchups?kid=118");

        Assert.Contains("data-pair=\"1\"", html);
        Assert.DoesNotContain("data-pair=\"2\"", html);
        Assert.Contains("href=\"/kvk/matchups\"", html);
    }

    [Fact]
    public async Task Unknown_kingdom_filter_says_so()
    {
        using var f = FactoryWith(MatchupsFake());
        var kid = AbsentKid();

        var (status, html) = await GetAsync(f, $"/kvk/matchups?kid={kid}");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-kvk-nopair", html);
    }

    [Fact]
    public async Task Home_kingdom_pairing_is_highlighted()
    {
        using var f = FactoryWith(MatchupsFake());
        await SetHome(f, 1);

        var (_, html) = await GetAsync(f, "/kvk/matchups");

        var row = Regex.Match(html, "<tr [^>]*data-pair=\"1\"[\\s\\S]*?</tr>").Value;
        Assert.Contains("k-kvk-pair--home", row);
        Assert.Contains("Your kingdom", row);
    }

    [Fact]
    public async Task Pairings_page_makes_one_matchups_call_per_view_and_stays_bounded()
    {
        var fake = MatchupsFake();
        using var f = FactoryWith(fake);
        await SetListPageSize(f, 25);

        await GetAsync(f, "/kvk/matchups");
        var afterFirst = fake.KvkMatchups.Calls;
        var (_, html) = await GetAsync(f, "/kvk/matchups");

        // The page reads the SQL table; the API is asked once per view here (caching lives in the resilient client,
        // which this fake replaces). The point of the bound is that the page never lists the whole season.
        Assert.Equal(afterFirst + 1, fake.KvkMatchups.Calls);
        Assert.True(html.Length < 60_000, $"page is {html.Length} characters");
    }

    [Fact]
    public async Task Pairings_page_in_arabic_is_rtl_with_arabic_title()
    {
        using var f = FactoryWith(MatchupsFake());

        var (status, html) = await GetAsync(f, "/kvk/matchups", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("مواجهات", html);
    }

    [Fact]
    public async Task Pairings_count_chip_is_hidden_when_the_matchups_call_is_unavailable()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(MightPulseStatus.Unavailable);
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kvk/matchups");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("id=\"matchups-count\"", html);
        Assert.DoesNotContain("aria-describedby=\"matchups-count\"", html);
    }
}
