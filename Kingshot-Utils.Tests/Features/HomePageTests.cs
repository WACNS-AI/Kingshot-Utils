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
    public async Task Home_renders_in_arabic_rtl()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (status, html) = await GetAsync(f, "/", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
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
