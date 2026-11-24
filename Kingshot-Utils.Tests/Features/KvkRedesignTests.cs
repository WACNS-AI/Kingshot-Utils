using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Access;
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
        Assert.Contains("kc-hero", html);
        Assert.Contains("kc-split", html);
        Assert.Contains("Season 23", html);
        Assert.DoesNotContain("data-countdown", html);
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

        Assert.Contains("<time data-countdown datetime=\"", html);
        Assert.Contains("kc-live", html);
        Assert.Contains("Day II ends in", html);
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
        Assert.Contains("prep-result--win", ended);
        var live = Regex.Match(html, "<li class=\"[^\"]*\" data-prep-day=\"2\"[\\s\\S]*?</li>").Value;
        Assert.DoesNotContain("prep-result", live);
    }

    [Fact]
    public async Task Head_to_head_is_an_open_fold()
    {
        using var f = FactoryWith(KvkFake());

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Contains("<details class=\"kc-panel kc-fold\" data-block=\"head-to-head\" open", html);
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
        Assert.Contains("kvk-empty", html);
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
        Assert.Contains("kc-hero", html);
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
}
