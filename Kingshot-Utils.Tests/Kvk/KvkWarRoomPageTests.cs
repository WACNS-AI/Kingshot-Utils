using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary>
/// /kvk/{kid} as a war room (spec S5-b2, fix plan 3.12 check 4) on a real site with a fake MightPulse: a live prep day lights the page
/// (<c>data-mood</c>, the band), and the three switches (<c>kvk.warroom.page_mood</c>, <c>chrome_glow</c>, <c>enabled</c>) turn each part off.
/// </summary>
public sealed class KvkWarRoomPageTests
{
    private const string Url = "/kvk/1241";

    /// <summary>Day 1 ended, day 2 live (started 12 hours ago, ends in 12), day 3 starts in 36 hours.</summary>
    private static KvkScoresDto LiveScores()
    {
        var now = DateTimeOffset.UtcNow;
        long Ts(DateTimeOffset t) => t.ToUnixTimeSeconds();
        return new KvkScoresDto
        {
            Ok = true,
            Season = 23,
            Stage = "armament",
            Kingdom = 1241,
            Opponent = 1305,
            Score = 900,
            OpponentScore = 700,
            UpdatedAt = now,
            Days =
            [
                new KvkDayScoreDto
                {
                    Day = 1,
                    Name = "I",
                    Status = "Ended",
                    KingdomScore = 500,
                    OpponentScore = 300,
                    BeginTs = Ts(now.AddHours(-36)),
                    EndTs = Ts(now.AddHours(-12)),
                },
                new KvkDayScoreDto
                {
                    Day = 2,
                    Name = "II",
                    Status = "In Progress",
                    KingdomScore = 400,
                    OpponentScore = 400,
                    BeginTs = Ts(now.AddHours(-12)),
                    EndTs = Ts(now.AddHours(12)),
                },
                new KvkDayScoreDto
                {
                    Day = 3,
                    Name = "III",
                    Status = "Upcoming",
                    BeginTs = Ts(now.AddHours(36)),
                    EndTs = Ts(now.AddHours(60)),
                },
            ],
        };
    }

    private static SiteFactory NewFactory()
    {
        var fake = new FakeMightPulseClient();
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(LiveScores());
        return new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));
    }

    private static async Task<string> HtmlAsync(SiteFactory f)
    {
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var res = await client.GetAsync(Url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static Task SetAsync(SiteFactory f, string key, string json) =>
        f.Services.GetRequiredService<ISettings>().SetAsync(key, json, null);

    [Fact]
    public async Task A_live_prep_day_shows_the_band_the_prep_mood_and_the_live_edge()
    {
        using var f = NewFactory();

        var html = await HtmlAsync(f);

        Assert.Contains("data-warband=\"prep\"", html);
        Assert.Contains("data-warband-live", html);
        Assert.Contains("data-mood=\"prep\"", html);
        Assert.Contains("data-live-edge=\"on\"", html);
    }

    [Fact]
    public async Task With_the_page_mood_switched_off_the_site_mood_stays()
    {
        using var f = NewFactory();
        await SetAsync(f, "kvk.warroom.page_mood", "false");

        var html = await HtmlAsync(f);

        Assert.Contains("data-warband=\"prep\"", html);
        Assert.DoesNotContain("data-mood=\"prep\"", html);
    }

    [Fact]
    public async Task With_the_chrome_glow_switched_off_the_edge_is_off()
    {
        using var f = NewFactory();
        await SetAsync(f, "kvk.warroom.chrome_glow", "false");

        var html = await HtmlAsync(f);

        Assert.Contains("data-live-edge=\"off\"", html);
        Assert.Contains("data-mood=\"prep\"", html);
    }

    [Fact]
    public async Task With_the_war_room_switched_off_the_page_keeps_the_previous_layout()
    {
        using var f = NewFactory();
        await SetAsync(f, "kvk.warroom.enabled", "false");

        var html = await HtmlAsync(f);

        Assert.DoesNotContain("data-warband=", html);
        Assert.DoesNotContain("data-mood=\"prep\"", html);
    }
}
