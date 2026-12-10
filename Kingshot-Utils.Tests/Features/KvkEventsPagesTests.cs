using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KvkEventsPagesTests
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

    private static FakeMightPulseClient KvkFake(bool scores = true)
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        if (scores)
            fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        else
            fake.KvkScores.Returns(MightPulseStatus.NotFound);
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

    private static Task SetHome(SiteFactory f, int? kid) =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = kid });

    [Fact]
    public async Task Kvk_redirects_to_home_kingdom_when_set()
    {
        using var f = FactoryWith(new FakeMightPulseClient());
        await SetHome(f, 1241);

        var res = await Client(f).GetAsync("/kvk");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/kvk/1241", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Kvk_without_home_shows_a_kingdom_form_and_go_redirects()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kvk");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/kvk/go\"", html);
        Assert.Equal(0, fake.TotalCalls);

        var ok = await Client(f).GetAsync("/kvk/go?kid=%201241");
        Assert.Equal("/kvk/1241", ok.Headers.Location!.OriginalString);

        var (_, bad) = await GetAsync(f, "/kvk/go?kid=abc");
        Assert.Contains("data-validation=\"KingdomGo\"", bad);
    }

    [Fact]
    public async Task Kvk_without_published_scores_still_shows_matchup()
    {
        using var f = FactoryWith(KvkFake(scores: false));

        var (status, html) = await GetAsync(f, "/kvk/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/kingdoms/1305\"", html);
        Assert.Contains("Scores for this matchup have not been published yet.", html);
        Assert.DoesNotContain("data-problem", html);
        Assert.DoesNotContain("name=\"retry-after\"", html);
    }

    [Fact]
    public async Task Kvk_page_shows_totals_prep_days_and_head_to_head()
    {
        using var f = FactoryWith(KvkFake());

        var (status, html) = await GetAsync(f, "/kvk/1241");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(5, Regex.Matches(html, "data-prep-day=\"").Count);
        Assert.Contains("data-outcome=\"win\"", html);
        Assert.Contains("data-outcome=\"loss\"", html);
        Assert.Contains("datetime=\"2026-11-02T00:00:00Z\"", html);
        Assert.Contains("data-h2h=\"gov_power\"", html);
        Assert.Contains("data-h2h=\"kills\"", html);
        Assert.Equal(6, Regex.Matches(html, "data-h2h=\"").Count);
        Assert.Contains("Ended", html);
    }

    [Fact]
    public async Task In_progress_day_adds_5_minute_refresh_and_leads_with_the_score_block()
    {
        var fake = KvkFake();
        fake.KvkScores.Returns(
            TestFixtures.Load<KvkScoresDto>("kvk_scores.json") with
            {
                Days =
                [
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
                    },
                ],
            }
        );
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Contains("<meta name=\"retry-after\" content=\"300\"", html);
        Assert.Contains("In progress", html);
        Assert.True(
            html.IndexOf("data-block=\"scores\"", StringComparison.Ordinal)
                < html.IndexOf("id=\"head-to-head\"", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task In_progress_day_is_not_tinted_or_labelled_won_or_lost()
    {
        var fake = KvkFake();
        fake.KvkScores.Returns(
            TestFixtures.Load<KvkScoresDto>("kvk_scores.json") with
            {
                Days =
                [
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
                    },
                ],
            }
        );
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kvk/1241");

        var live = Regex.Match(html, "<li class=\"([^\"]*)\" data-prep-day=\"2\"[^>]*>").Value;
        Assert.Contains("k-kvk-day--live", live);
        Assert.Contains("data-outcome=\"none\"", live);
        Assert.DoesNotContain("k-kvk-day--win", live);
        Assert.DoesNotContain(": won", html);
        Assert.Contains("data-outcome=\"loss\"", html); // the ended day keeps its result
    }

    [Fact]
    public async Task Pending_scores_emit_retry_after()
    {
        var fake = KvkFake();
        fake.KvkScores.Result = new MightPulseResult<KvkScoresDto>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(8));
        using var f = FactoryWith(fake);

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.Contains("<meta name=\"retry-after\" content=\"8\"", html);
        Assert.Contains("data-problem=\"Pending\"", html);
    }

    [Fact]
    public async Task Without_an_in_progress_day_there_is_no_refresh()
    {
        using var f = FactoryWith(KvkFake());

        var (_, html) = await GetAsync(f, "/kvk/1241");

        Assert.DoesNotContain("name=\"retry-after\"", html);
    }

    [Fact]
    public async Task Forbidden_shows_mighty_required_message()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Result = new MightPulseResult<KvkDto>(MightPulseStatus.Forbidden, ErrorCode: "mighty_required");
        using var f = FactoryWith(fake);

        foreach (var url in new[] { "/kvk/1241" })
        {
            var (_, html) = await GetAsync(f, url);
            Assert.Contains("data-problem=\"Forbidden\"", html);
            Assert.Contains("isn&#x27;t available on this site", html);
            Assert.DoesNotContain("Mighty", html); // visitors never see the data provider or its plans
        }

        var (_, ar) = await GetAsync(f, "/kvk/1241", "ar");
        Assert.Contains("data-problem=\"Forbidden\"", ar);
        Assert.DoesNotContain("Mighty", ar);
    }

    [Fact]
    public async Task Matchups_page_lists_pairs_with_links_and_pages()
    {
        var fake = new FakeMightPulseClient();
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kvk/matchups");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("href=\"/kvk/1\"", html);
        Assert.Contains("href=\"/kvk/118\"", html);
        Assert.Matches("href=\"[^\"]*[?&]page=2\"", html);

        var (_, filtered) = await GetAsync(f, "/kvk/matchups?kid=118");
        Assert.Contains("href=\"/kvk/1\"", filtered);
        Assert.DoesNotContain("href=\"/kvk/2\"", filtered);
    }

    [Fact]
    public async Task Invalid_kingdom_id_makes_no_call()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/kvk/9999999");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-problem=\"InvalidRequest\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Unknown_kingdom_is_404()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(MightPulseStatus.NotFound);
        using var f = FactoryWith(fake);

        var kvkPage = await GetAsync(f, "/kvk/5");
        Assert.Equal(HttpStatusCode.NotFound, kvkPage.Status);
        Assert.Contains("data-kvk-none", kvkPage.Html);
        Assert.DoesNotContain("Check the ID", kvkPage.Html);
    }

    [Fact]
    public async Task Pages_render_in_arabic_rtl()
    {
        using var f = FactoryWith(KvkFake());

        var (status, html) = await GetAsync(f, "/kvk/1241", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
    }
}
