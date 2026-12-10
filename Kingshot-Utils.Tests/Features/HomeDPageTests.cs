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

/// <summary>Home as the War Room: hero countdowns, gift card, intel feed, alliance tools and the folded kingdom block.</summary>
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
    public async Task Home_has_war_room_three_countdowns_and_split_bar()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (status, html) = await GetAsync(f, "/");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Matches("<div class=\"k-card k-card--hero[^\"]*\"[^>]*id=\"war-room\"", html);
        // The header strip (S7-b) adds its own reset countdown above the page: the war room's three are in the page.
        Assert.Equal(3, Regex.Count(html[html.IndexOf("<main", StringComparison.Ordinal)..], "<time [^>]*data-k-countdown"));
        Assert.Matches("class=\"k-home-split\" role=\"img\"", html);
        Assert.Contains("#1241 ·", html);
        Assert.Contains("#1305 ·", html);
        Assert.Contains("<p class=\"k-home-split-totals\" dir=\"ltr\">", html);
        // The daily reset countdown sits inside the reset hook and repeats (a period, never a reload); an event's start reloads once.
        Assert.Matches("data-calendar-reset[\\s\\S]*?<time [^>]*data-k-countdown[^>]*data-repeat=\"86400\"[^>]*data-reload=\"0\"", html);
        Assert.Equal(1, Regex.Count(html[html.IndexOf("<main", StringComparison.Ordinal)..], "data-repeat=\""));
    }

    [Fact]
    public async Task Prep_day_status_line_names_day_and_total()
    {
        var fake = ConfiguredFake();
        var scores = TestFixtures.Load<KvkScoresDto>("kvk_scores.json");
        fake.KvkScores.Returns(
            scores with
            {
                Days = scores.Days!.Select(d => d.Day == 2 ? d with { Status = "In Progress" } : d).ToList(),
            }
        );
        using var f = FactoryWith(fake);
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("KvK prep · day 2 of 5", html);
        // The prep days are a phase bar: day 1 done, day 2 now, the rest next.
        Assert.Equal(5, Regex.Count(html, "class=\"k-phase__step\""));
        Assert.Matches("data-state=\"done\"[^>]*>[\\s\\S]*?Day 1[\\s\\S]*?data-state=\"now\" aria-current=\"step\"", html);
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
        Assert.Contains("Claim for <bdi>Hero</bdi>", html);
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
    public async Task Hidden_features_drop_their_tiles()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync(BearHuntFeatures.View, "off");
        await access.SaveAsync(HistoryFeatures.Watchlist, "off");

        var (_, html) = await GetAsync(f, "/");

        Assert.DoesNotContain("href=\"/bear-hunt\"", html);
        Assert.DoesNotContain("href=\"/watchlist\"", html);
        Assert.Contains("href=\"/sign-ups\"", html);
        // Member activity is owner-only by default, so a guest's menu no longer lists it (it used to be a dead link).
        Assert.DoesNotContain("href=\"/history/quiet\"", html);
    }

    [Fact]
    public async Task Only_the_kvk_tile_remains_when_every_gated_tool_is_hidden_and_no_tag()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f, tag: null);
        var access = f.Services.GetRequiredService<FeatureAccessStore>();
        foreach (var key in new[] { BearHuntFeatures.View, EventFeatures.Signups, HistoryFeatures.Watchlist, HistoryFeatures.Quiet })
            await access.SaveAsync(key, "off");

        var (_, html) = await GetAsync(f, "/");

        Assert.Single(Regex.Matches(html, "class=\"k-home-tile\""));
        Assert.DoesNotContain("data-tone", html);
        Assert.Contains("href=\"/kvk\"", html);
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
        Assert.Contains("غرفة العمليات", html);
        Assert.Contains("موجز المعلومات", html);
        Assert.Matches("<time [^>]*dir=\"ltr\"[^>]*data-k-countdown", html);
        Assert.Contains("<span class=\"k-code-chip\" dir=\"ltr\">GIFT01</span>", html);
    }

    [Fact]
    public async Task Kingdom_and_alliance_fold_is_open_and_keeps_power_gain_stat()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Matches("<details id=\"home-kingdom-fold\" class=\"k-fold\" open", html);
        Assert.Contains("data-section=\"alliance\"", html);
        Assert.Contains("data-section=\"kingdom\"", html);
        Assert.Matches("data-stat=\"power-gain\"", html);
    }

    [Fact]
    public async Task Retry_after_meta_still_emitted_for_pending_sections()
    {
        var fake = ConfiguredFake();
        fake.Alliance.Result = new MightPulseResult<AllianceDto>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7));
        using var f = FactoryWith(fake);
        await Configure(f);

        var (_, html) = await GetAsync(f, "/");

        Assert.Contains("<meta name=\"retry-after\" content=\"7\"", html);
    }

    [Fact]
    public async Task Full_calendar_link_shows_only_when_the_calendar_is_visible()
    {
        using var f = FactoryWith(ConfiguredFake());
        await Configure(f);
        var (_, shown) = await GetAsync(f, "/");
        Assert.Contains("Full calendar", shown);

        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(EventFeatures.Calendar, "off");
        var (_, hidden) = await GetAsync(f, "/");
        Assert.DoesNotContain("Full calendar", hidden);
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
            "HomeKc.WarRoom",
            "HomeKc.Status.KvkPrep",
            "HomeKc.Status.Next",
            "HomeKc.Status.Quiet",
            "HomeKc.Sub.Matchup",
            "HomeKc.Sub.Bye",
            "HomeKc.Sub.Kingdom",
            "HomeKc.Sub.Leading",
            "HomeKc.Sub.Behind",
            "HomeKc.Sub.Level",
            "HomeKc.Tile.Reset",
            "HomeKc.Tile.NextEvent",
            "HomeKc.Tile.KvkDay",
            "HomeKc.Tile.Then",
            "HomeKc.Tile.None",
            "HomeKc.Gift.Count.One",
            "HomeKc.Gift.Count.Other",
            "HomeKc.Gift.Count.None",
            "HomeKc.Gift.Stopped.Cap",
            "HomeKc.Gift.Stopped.NotEligible",
            "HomeKc.Tools.Title",
            "HomeKc.Tool.Roster",
            "HomeKc.Tool.History",
            "HomeKc.Fold.Title",
            "HomeKc.CalendarLink",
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
