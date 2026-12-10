using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class HomePageTests
{
    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static async Task<(HttpStatusCode Status, string Html)> GetAsync(SiteFactory f, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }).SendAsync(req);
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private static Task Configure(SiteFactory f, int? kid = 1241, string? tag = "NAM") =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = kid, HomeAllianceTag = tag });

    private static long Unix(DateTimeOffset t) => t.ToUnixTimeSeconds();

    private static FakeMightPulseClient ConfiguredFake()
    {
        var now = DateTimeOffset.UtcNow;
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.Events.Returns(
            new KingdomEventsDto
            {
                Kid = 1241,
                Categories =
                [
                    new EventCategoryDto
                    {
                        Name = "Battle",
                        Events =
                        [
                            new KingdomEventDto
                            {
                                Name = "Already started",
                                BeginTs = Unix(now.AddHours(-3)),
                                EndTs = Unix(now.AddHours(3)),
                            },
                            new KingdomEventDto
                            {
                                Name = "Bear Hunt",
                                BeginTs = Unix(now.AddHours(4)),
                                EndTs = Unix(now.AddHours(5)),
                            },
                            new KingdomEventDto { Name = "Arena reset", BeginTs = Unix(now.AddHours(20)) },
                        ],
                    },
                ],
            }
        );
        return fake;
    }

    [Fact]
    public async Task Unconfigured_home_shows_search_and_setup_note()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("action=\"/intel\"", html);
        Assert.Contains("action=\"/kingdoms/go\"", html);
        Assert.Contains("data-state=\"not-configured\"", html);
        Assert.DoesNotContain("class=\"k-chronicle\"", html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Configured_home_shows_alliance_kvk_and_next_events()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        // KvK card: both kingdoms, five day cells, the scores' age.
        Assert.Contains("data-section=\"kvk\"", html);
        Assert.Contains("href=\"/kingdoms/1305\"", html);
        Assert.Equal(5, Regex.Count(html, "data-day-cell=\""));
        Assert.Contains("data-outcome=\"win\"", html);
        Assert.Contains("data-outcome=\"loss\"", html);
        // An ended day's result is a visible mark too, not only its colour (WCAG 1.4.1).
        Assert.Contains("data-day-mark=\"win\"", html);
        Assert.Contains("data-day-mark=\"loss\"", html);
        // Alliance card: name, power, members against the cap of 100.
        Assert.Contains("data-section=\"alliance\"", html);
        Assert.Contains("NewAgeMonarchs", html);
        Assert.Contains("href=\"/alliances/1241/NAM\"", html);
        Assert.Contains("aria-valuemax=\"100\"", html);
        Assert.Contains("aria-valuenow=\"97\"", html);
        // Next events live in the War Room tiles: upcoming only, in start order.
        Assert.Contains("data-section=\"war-room\"", html);
        Assert.DoesNotContain("data-section=\"events\"", html);
        // The header strip (S7-b) may list an event that already started; the page itself does not.
        Assert.DoesNotContain("Already started", html[html.IndexOf("<main", StringComparison.Ordinal)..]);
        Assert.True(html.IndexOf("Bear Hunt", StringComparison.Ordinal) < html.IndexOf("Arena reset", StringComparison.Ordinal));
        Assert.DoesNotContain("class=\"k-chronicle\"", html);
        // Alliance card: the 7-day growth stat is held for snapshots and says so.
        Assert.Matches(@"data-stat=""power-gain""[\s\S]*?k-stat__value[^>]*><span dir=""ltr"">Not available</span>", html);
        Assert.DoesNotContain("data-problem", html);
        // The alliance swatch never names series 0 (a colour index below 1 would drop the swatch).
        Assert.DoesNotContain("--k-series-0", html);
        // The kingdom's player count is shown whole, and its power carries the exact value.
        Assert.Matches(@"data-stat=""players""[\s\S]*?k-stat__value[^>]*><span dir=""ltr"">2,245</span>", html);
    }

    [Fact]
    public async Task Home_power_gain_comes_from_history()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        for (var i = 8; i >= 0; i--)
            await Kingshot_Utils.Tests.History.HistoryStoreTests.SeedAlliance(
                db,
                125000066,
                today.AddDays(-i),
                "NAM",
                30_000_000_000 + (8 - i) * 100_000_000L
            );

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains(@"data-stat=""power-gain"" data-value=""700000000""", html);
    }

    [Fact]
    public async Task Home_power_gain_is_not_available_without_baseline()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        await Kingshot_Utils.Tests.History.HistoryStoreTests.SeedAlliance(db, 125000066, DateOnly.FromDateTime(DateTime.UtcNow), "NAM", 1);

        var (_, html) = await GetAsync(f, "/");

        Assert.Matches(@"data-stat=""power-gain""[\s\S]*?k-stat__value[^>]*><span dir=""ltr"">Not available</span>", html);
    }

    [Fact]
    public async Task One_failing_section_does_not_break_page()
    {
        var fake = ConfiguredFake();
        fake.Events.Returns(MightPulseStatus.Unavailable);
        using var f = FactoryWith(fake);
        await Configure(f);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("NewAgeMonarchs", html);
        // Tiles 2 and 3 both carry the events call, so both show its problem.
        Assert.Equal(2, Regex.Matches(html, "data-problem=\"Unavailable\"").Count);
        Assert.Contains("data-section=\"kvk\"", html);
    }

    [Fact]
    public async Task Pending_kvk_scores_on_home_emit_retry_after()
    {
        var fake = ConfiguredFake();
        fake.KvkScores.Result = new MightPulseResult<KvkScoresDto>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(9));
        using var f = FactoryWith(fake);
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("<meta name=\"retry-after\" content=\"9\"", html);
        Assert.Contains("data-problem=\"Pending\"", html);
    }

    [Fact]
    public async Task In_progress_day_on_home_is_live_not_won_or_lost()
    {
        var fake = ConfiguredFake();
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
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("data-day-cell=\"2\" data-status=\"inprogress\" data-outcome=\"none\"", html);
        Assert.DoesNotContain("data-outcome=\"win\"", html);
        Assert.Single(Regex.Matches(html, "data-day-mark=\"")); // only the ended day 1
        Assert.Contains("<meta name=\"retry-after\" content=\"300\"", html);
    }

    [Fact]
    public async Task Home_renders_in_arabic_rtl()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (status, html) = await GetAsync(f, "/", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("data-section=\"kvk\"", html);
    }

    [Fact]
    public async Task Unconfigured_home_shows_setup_link_only_to_owner()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (_, anonymous) = await GetAsync(f, "/");
        Assert.DoesNotContain("Check back soon", anonymous);
        Assert.Contains("data-welcome", anonymous);
        Assert.DoesNotContain("href=\"/admin\"", anonymous);

        var owner = await Kingshot_Utils.Tests.Admin.AdminSession.SignedInAsync(f);
        var html = await (await owner.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/admin\"", html);
        Assert.Contains("data-welcome", html);
        Assert.DoesNotContain("Check back soon", html);
    }
}
