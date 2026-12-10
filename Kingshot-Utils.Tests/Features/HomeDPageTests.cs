using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>Home's gift card, intel feed and first screen. The War Room, the alliance tool tiles and the kingdom fold are gone (S9-c).</summary>
public class HomeDPageTests
{
    private const string Gid = "123456789";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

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

    private static Task Configure(SiteFactory f, int? kid = 1241, string? tag = "NAM", int? feedItems = null) =>
        f
            .Services.GetRequiredService<ISiteSettingsService>()
            .SaveAsync(
                new SiteSettings
                {
                    HomeKingdomId = kid,
                    HomeAllianceTag = tag,
                    HomeFeedItems = feedItems ?? 6,
                }
            );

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
    public async Task The_War_Room_the_tool_tiles_and_the_kingdom_fold_are_gone()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.DoesNotContain("id=\"war-room\"", html);
        Assert.DoesNotContain("data-section=\"war-room\"", html);
        Assert.DoesNotContain("home-kingdom-fold", html);
        Assert.DoesNotContain("class=\"k-home-tile\"", html);
        Assert.DoesNotContain("data-calendar-reset", html);
        Assert.DoesNotContain("k-home-count", html);
        // The daily reset countdown is the header strip's now (S7-b), on every page.
        Assert.Contains("data-day-strip", html);
        // A signed-out visitor has no kingdom of their own, so there is no KvK now card either.
        Assert.DoesNotContain("data-section=\"kvk-now\"", html);
    }

    [Fact]
    public async Task Unconfigured_home_keeps_search_panels_and_marker()
    {
        using var f = FactoryWith(new FakeMightPulseClient());

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("data-state=\"not-configured\"", html);
        Assert.Contains("action=\"/intel\"", html);
        Assert.Contains("action=\"/kingdoms/go\"", html);
        Assert.Matches("class=\"k-card[^\"]*\"[^>]*aria-labelledby=\"welcome-search-title\"", html);
        Assert.DoesNotContain("/players/lookup", html);
    }

    [Fact]
    public async Task Gift_card_shows_count_and_newest_code()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        await f.Services.GetRequiredService<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("id=\"gift-card\"", html);
        Assert.Contains("1 free gift code", html);
        Assert.Contains("Newest:", html);
        Assert.Contains("<span class=\"k-code-chip\" dir=\"ltr\">GIFT01</span>", html);
    }

    [Fact]
    public async Task Gift_card_hidden_when_gift_codes_hidden()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(GiftCodeFeatures.List, "off");

        var (_, html) = await GetAsync(f, "/");

        Assert.DoesNotContain("id=\"gift-card\"", html);
    }

    [Fact]
    public async Task Anonymous_claim_is_a_link_not_a_form()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        await f.Services.GetRequiredService<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("href=\"/gift-codes\"", html);
        Assert.DoesNotContain("action=\"/home/claim\"", html);
    }

    [Fact]
    public async Task Approved_registered_governor_sees_a_claim_form_with_antiforgery_and_their_name()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid, name: "Hero");
        var holder = await env.PlayerAsync(Gid, "holder");
        var claimant = await ApprovedClaimantAsync(env, holder);
        Assert.Equal(RegisterResult.Registered, (await env.Get<GiftCodePlayers>().RegisterSelfAsync(Gid)).Result);
        await env.PublishAsync("GIFT01");
        await env.Configure(s => s with { HomeKingdomId = 1241 });

        var html = await (await claimant.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains("action=\"/home/claim\"", html);
        Assert.Contains("name=\"__RequestVerificationToken\"", html);
        Assert.Contains("Claim all (1) for ", html);
        Assert.Contains("Hero", html);
    }

    [Fact]
    public async Task Claim_result_line_after_post()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        var holder = await env.PlayerAsync(Gid, "holder");
        var claimant = await ApprovedClaimantAsync(env, holder);
        Assert.Equal(RegisterResult.Registered, (await env.Get<GiftCodePlayers>().RegisterSelfAsync(Gid)).Result);
        await env.PublishAsync("GIFT01");
        await env.Configure(s => s with { HomeKingdomId = 1241 });

        var post = await claimant.PostFormAsync("/", "/home/claim");
        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        var html = "";
        Assert.True(
            await Eventually.UntilAsync(async () =>
            {
                html = await (await claimant.GetAsync("/")).Content.ReadAsStringAsync();
                return html.Contains("Redeemed 1, already had 0.", StringComparison.Ordinal);
            })
        );

        Assert.Matches("role=\"status\"[^>]*>[\\s\\S]*?Redeemed 1, already had 0\\.", html);
    }

    [Fact]
    public async Task Claim_stop_reason_renders_its_text()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        var holder = await env.PlayerAsync(Gid, "holder");
        var claimant = await ApprovedClaimantAsync(env, holder);
        Assert.Equal(RegisterResult.Registered, (await env.Get<GiftCodePlayers>().RegisterSelfAsync(Gid)).Result);
        await env.PublishAsync("GIFT01");
        await env.Configure(s => s with { HomeKingdomId = 1241 });
        await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);

        await claimant.PostFormAsync("/", "/home/claim");
        var html = "";
        Assert.True(
            await Eventually.UntilAsync(async () =>
            {
                html = await (await claimant.GetAsync("/")).Content.ReadAsStringAsync();
                return html.Contains("Redeeming is paused right now. Try again later.", StringComparison.Ordinal);
            })
        );
    }

    [Fact]
    public async Task Feed_shows_rows_with_ages_and_links_and_is_capped()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f, feedItems: 3);
        var codes = f.Services.GetRequiredService<GiftCodeStore>();
        for (var i = 1; i <= 5; i++)
            await codes.AddByOwnerAsync($"CODE0{i}", null);

        var (_, html) = await GetAsync(f, "/");

        Assert.Equal(3, Regex.Count(html, "data-feed-row"));
        Assert.Contains("href=\"/gift-codes\"", html);
        Assert.Contains("just now", html);
        Assert.Contains("gift codes", html);
        Assert.Contains("data-section=\"feed\"", html);
    }

    [Fact]
    public async Task Feed_empty_line_when_nothing_new()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("data-feed-empty", html);
        Assert.Contains("Nothing new right now.", html);
    }

    [Fact]
    public async Task Arabic_home_is_rtl_and_uses_arabic_copy()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        await f.Services.GetRequiredService<GiftCodeStore>().AddByOwnerAsync("GIFT01", null);

        var (status, html) = await GetAsync(f, "/", "ar");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("موجز المعلومات", html);
        Assert.Contains("<span class=\"k-code-chip\" dir=\"ltr\">GIFT01</span>", html);
    }

    [Fact]
    public void Batch_2_home_keys_the_feed_and_pages_emit_exist_in_both_languages()
    {
        string[] keys =
        [
            "HomeKc.Feed.Code",
            "HomeKc.Feed.Watch",
            "HomeKc.Feed.Quiet.One",
            "HomeKc.Feed.Quiet.Other",
            "HomeKc.Feed.Source.Codes",
            "HomeKc.Feed.Source.Watchlist",
            "HomeKc.Feed.Source.Roster",
            "HomeKc.Age.Now",
            "HomeKc.Age.Minutes.One",
            "HomeKc.Age.Minutes.Other",
            "HomeKc.Age.Hours.One",
            "HomeKc.Age.Hours.Other",
            "HomeKc.Age.Days.One",
            "HomeKc.Age.Days.Other",
            "HomeKc.Gift.Count.One",
            "HomeKc.Gift.Count.Other",
            "HomeKc.Gift.Count.None",
            "HomeKc.Gift.Stopped.Cap",
            "HomeKc.Gift.Stopped.NotEligible",
        ];
        var en = ResxKeys("SharedResource.resx");
        var ar = ResxKeys("SharedResource.ar.resx");
        foreach (var key in keys)
        {
            Assert.Contains(key, en);
            Assert.Contains(key, ar);
        }
    }

    private static HashSet<string> ResxKeys(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return XDocument
            .Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file))
            .Root!.Elements("data")
            .Select(e => (string)e.Attribute("name")!)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>A signed-in claimant whose claim on <see cref="Gid"/> is approved, so the claimant's account is linked to it.</summary>
    private static async Task<UserSession> ApprovedClaimantAsync(RedeemEnv env, UserSession holder)
    {
        var claimant = await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", "claimant", name: "Claimant"));
        var claims = env.Get<GovernorClaimStore>();
        var claim = await claims.CreateAsync(Gid, claimant.UserId!.Value, holder.UserId!.Value, null, Png, "image/png");
        Assert.Equal(ClaimDecisionResult.Done, await claims.ApproveAsync(claim.Id, null));
        return claimant;
    }
}
