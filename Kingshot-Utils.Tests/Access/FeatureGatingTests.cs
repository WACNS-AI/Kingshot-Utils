using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Access;

public class FeatureGatingTests
{
    private const string Profile = "/players/183828662";

    private static SiteFactory NewSite(FakeMightPulseClient fake)
    {
        var dto = TestFixtures.Load<PlayerDto>("player_full.json");
        fake.Player.Returns(dto with { Player = dto.Player! with { X = 123, Y = 456 } });
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Ranks.Returns(TestFixtures.Load<RanksDto>("ranks_personal_power.json"));
        fake.Events.Returns(TestFixtures.Load<KingdomEventsDto>("events.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        fake.KvkMatchups.Returns(TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json"));
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        return TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
    }

    private static Task Set(SiteFactory f, string key, string audience) =>
        f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync(key, audience);

    private static Task<UserSession> UserAsync(SiteFactory f) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "gate-user", name: "Gate User"));

    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    [Fact]
    public async Task Guest_profile_html_contains_no_coordinates()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var html = await Body(await new UserSession(f).GetAsync(Profile));
        Assert.DoesNotContain("X 123", html);
        Assert.DoesNotContain("Y 456", html);
        Assert.DoesNotContain("123", html[html.IndexOf("data-stat=\"coordinates\"", StringComparison.Ordinal)..]);
        Assert.Contains("data-feature-gate=\"signin\"", html);
    }

    [Fact]
    public async Task Signed_in_profile_shows_coordinates()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var html = await Body(await (await UserAsync(f)).GetAsync(Profile));
        Assert.Contains("X 123", html);
        Assert.Contains("Y 456", html);
        Assert.DoesNotContain("data-feature-gate", html);
    }

    [Fact]
    public async Task Heroes_gate_replaces_heroes_and_gear_with_the_notice()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "player.heroes-gear", "signed-in");
        var html = await Body(await new UserSession(f).GetAsync(Profile));
        Assert.DoesNotContain("k-hero-row", html);
        Assert.DoesNotContain("Champion's Helm", html);
        Assert.Contains("data-feature-gate=\"signin\"", html);

        var signedIn = await Body(await (await UserAsync(f)).GetAsync(Profile));
        Assert.Contains("k-hero-row", signedIn);
    }

    [Fact]
    public async Task Off_hides_heroes_section_for_owner_too()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var before = await Body(await (await AdminSession.SignedInAsync(f)).GetAsync(Profile));
        Assert.Contains("id=\"heroes\"", before);

        await Set(f, "player.heroes-gear", "off");
        var html = await Body(await (await AdminSession.SignedInAsync(f)).GetAsync(Profile));
        Assert.DoesNotContain("id=\"heroes\"", html);
        Assert.DoesNotContain("id=\"govgear\"", html);
        Assert.DoesNotContain("k-hero-row", html);
        Assert.DoesNotContain("Champion's Helm", html);
    }

    [Fact]
    public async Task Other_kingdom_gated_when_browse_other_signed_in()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "kingdom.browse-other", "signed-in");
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 1241 });
        var guest = new UserSession(f);

        foreach (var url in new[] { "/kingdoms/1242", "/kingdoms/1242/boards/power", "/events/1242", "/kvk/1242" })
        {
            var res = await guest.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.OK, url);
            Assert.Contains("data-feature-gate=\"signin\"", await Body(res));
        }

        foreach (var url in new[] { "/kingdoms/1241", "/kingdoms/1241/boards/power", "/events/1241", "/kvk/1241" })
        {
            Assert.DoesNotContain("data-feature-gate", await Body(await guest.GetAsync(url)));
        }

        var user = await UserAsync(f);
        Assert.DoesNotContain("data-feature-gate", await Body(await user.GetAsync("/kingdoms/1242")));
    }

    [Fact]
    public async Task Invalid_kingdom_id_is_validated_before_the_browse_gate()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "kingdom.browse-other", "signed-in");
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 1241 });
        foreach (var url in new[] { "/kingdoms/0", "/events/0", "/kvk/0", "/kingdoms/0/boards/power" })
        {
            Assert.DoesNotContain("data-feature-gate", await Body(await new UserSession(f).GetAsync(url)));
        }
    }

    [Fact]
    public async Task Browse_other_restricts_nothing_without_a_home_kingdom()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "kingdom.browse-other", "signed-in");
        var html = await Body(await new UserSession(f).GetAsync("/kingdoms/1242"));
        Assert.DoesNotContain("data-feature-gate", html);
    }

    [Fact]
    public async Task Lookup_hidden_feature_returns_404()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "player.lookup", "off");
        var user = await UserAsync(f);
        foreach (var url in new[] { "/players", "/players/lookup?id=183828662", Profile })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Gates_cover_alliances_compare_and_matchups()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "alliance.lookup", "signed-in");
        await Set(f, "alliance.compare", "off");
        await Set(f, "player.compare", "signed-in");
        await Set(f, "kvk.matchups", "signed-in");
        var guest = new UserSession(f);

        foreach (var url in new[] { "/alliances", "/alliances/1241/ABC", "/players/compare?ids=183828662", "/kvk/matchups" })
        {
            Assert.Contains("data-feature-gate=\"signin\"", await Body(await guest.GetAsync(url)));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await (await UserAsync(f)).GetAsync("/alliances/compare?a=1241:ABC&b=1241:DEF")).StatusCode);
    }

    [Fact]
    public async Task Plan_gate_shows_plan_name_and_links_plans_page()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "player.compare", "plan:supporter");
        var res = await (await UserAsync(f)).GetAsync("/players/compare?ids=183828662");
        var html = await Body(res);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-feature-gate=\"plan\"", html);
        Assert.Contains("Available on Supporter", html);
        Assert.Contains("href=\"/plans\"", html);
    }

    [Fact]
    public async Task Full_image_gate_controls_the_enlarged_link_only()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var guest = new UserSession(f);
        Assert.Contains("data-full-image", await Body(await guest.GetAsync(Profile)));

        await Set(f, "player.full-image", "signed-in");
        var gated = await Body(await guest.GetAsync(Profile));
        Assert.DoesNotContain("data-full-image", gated);
        Assert.Contains("class=\"k-avatar", gated); // the thumbnail stays
        Assert.Contains("data-full-image", await Body(await (await UserAsync(f)).GetAsync(Profile)));
    }

    [Fact]
    public async Task Nav_hides_players_and_alliances_when_their_lookup_is_off()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var guest = new UserSession(f);
        var before = await Body(await guest.GetAsync("/"));
        Assert.Contains("data-nav=\"scout.search\"", before);
        Assert.Contains("data-nav=\"alliance.mine\"", before);

        // The Search item stands for both lookups: it stays while one is on.
        await Set(f, "player.lookup", "off");
        var after = await Body(await guest.GetAsync("/"));
        Assert.Contains("data-nav=\"scout.search\"", after);
        Assert.Contains("data-nav=\"alliance.mine\"", after);

        await Set(f, "alliance.lookup", "off");
        var none = await Body(await guest.GetAsync("/"));
        Assert.DoesNotContain("data-nav=\"scout.search\"", none);
        Assert.DoesNotContain("data-nav=\"alliance.mine\"", none);
    }

    [Fact]
    public async Task Gated_spots_offer_no_sign_in_link_when_no_provider_is_enabled()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var guest = new UserSession(f);

        var html = await Body(await guest.GetAsync(Profile));
        Assert.Contains("data-feature-gate=\"signin\"", html);
        Assert.DoesNotContain("href=\"/signin", html);
        Assert.DoesNotContain("data-refresh-signin", html);

        await Kingshot_Utils.Tests.Accounts.SignInFlowTests.EnableAsync(f, "Google");
        var enabled = await Body(await guest.GetAsync(Profile));
        Assert.Contains("href=\"/signin?returnUrl=", enabled);
        Assert.Contains("data-refresh-signin", enabled);
    }

    [Fact]
    public async Task Refresh_button_follows_the_data_refresh_gate()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Kingshot_Utils.Tests.Accounts.SignInFlowTests.EnableAsync(f, "Google");
        var guest = new UserSession(f);
        var user = await UserAsync(f);

        Assert.Contains("data-refresh-signin", await Body(await guest.GetAsync(Profile)));

        await Set(f, "data.refresh", "plan:supporter");
        var plan = await Body(await user.GetAsync(Profile));
        Assert.Contains("data-refresh-plan", plan);
        Assert.Contains("Available on Supporter", plan);

        await Set(f, "data.refresh", "off");
        var off = await Body(await user.GetAsync(Profile));
        Assert.DoesNotContain("data-refresh", off.Replace("data-refresh-result", ""));
    }

    [Fact]
    public async Task Plans_page_lists_features_each_plan_unlocks()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await Set(f, "player.heroes-gear", "plan:supporter");
        var html = await Body(await new UserSession(f).GetAsync("/plans"));
        var cards = html.Split("<li class=\"k-card k-plan", StringSplitOptions.None).Skip(1).ToList();
        var free = cards.Single(c => c.Contains("data-plan=\"free\""));
        var supporter = cards.Single(c => c.Contains("data-plan=\"supporter\""));
        Assert.Contains("Heroes and gear", supporter);
        Assert.DoesNotContain("Heroes and gear", free);
        // Signed-in features are open on every plan; open-to-everyone ones are not perks.
        Assert.Contains("Player location", free);
        Assert.Contains("Player location", supporter);
        Assert.DoesNotContain("Alliance lookup", free);
    }
}
