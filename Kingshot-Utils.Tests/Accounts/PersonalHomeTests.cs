using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>A signed-in player's own home kingdom: saved on the account, used by home, KvK, events and the browse rule.</summary>
public class PersonalHomeTests
{
    internal static SiteFactory NewSite(FakeMightPulseClient fake)
    {
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        fake.Events.Returns(TestFixtures.Load<KingdomEventsDto>("events.json"));
        fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        return TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
    }

    internal static Task SiteHome(SiteFactory f, int kid) =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = kid });

    internal static Task<UserSession> PlayerAsync(SiteFactory f) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "home-user", name: "Home User"));

    private static Task<(int Kid, string? Tag)?> StoredAsync(SiteFactory f, long id) =>
        f.Services.CreateScope().ServiceProvider.GetRequiredService<UserHomeStore>().GetAsync(id);

    internal static Task<HttpResponseMessage> SaveAsync(UserSession s, string kingdom, string tag = "") =>
        s.PostFormAsync("/account", "/account/home", new() { ["kingdom"] = kingdom, ["tag"] = tag });

    [Fact]
    public async Task Linked_governor_is_visible_when_no_home_kingdom_is_configured()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        var player = await PlayerAsync(f);
        using var scope = f.Services.CreateScope();
        var links = scope.ServiceProvider.GetRequiredService<GovernorLinkStore>();
        Assert.Equal(GovernorLinkResult.Linked, await links.LinkAsync(player.UserId!.Value, "134423818"));

        var html = await (await player.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains("data-home-mode=\"command\"", html);
        Assert.Contains("data-section=\"my-player\"", html);
        Assert.Contains("href=\"/players/134423818\"", html);
        Assert.Empty(fake.KingdomRequests);
    }

    [Fact]
    public async Task Saving_a_home_kingdom_stores_it_and_kvk_and_events_open_on_it()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f, 2585);
        var player = await PlayerAsync(f);

        var res = await SaveAsync(player, "1241");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/account?r=home#acct-home", SignInFlowTests.Loc(res));
        Assert.Equal((1241, (string?)null), await StoredAsync(f, player.UserId!.Value));

        Assert.Equal("/kvk/1241", SignInFlowTests.Loc(await player.GetAsync("/kvk")));
        // /events moved to the schedule page, which opens on the player's home kingdom.
        Assert.Equal("/schedule", SignInFlowTests.Loc(await player.GetAsync("/events")));
        var schedule = await player.GetAsync("/schedule");
        Assert.Equal(HttpStatusCode.OK, schedule.StatusCode);
        Assert.Contains("value=\"1241\"", await schedule.Content.ReadAsStringAsync());
        // Visitors who are not signed in keep the site's home.
        Assert.Equal("/kvk/2585", SignInFlowTests.Loc(await new UserSession(f).GetAsync("/kvk")));
    }

    [Fact]
    public async Task Home_page_follows_the_players_kingdom_and_says_so()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        await SiteHome(f, 2585);
        var player = await PlayerAsync(f);
        await SaveAsync(player, "1241", "TAG");

        fake.KingdomRequests.Clear();
        var html = await (await player.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-home-personal=\"true\"", html);
        Assert.Contains(fake.KingdomRequests, r => r.Kid == 1241);
        Assert.DoesNotContain(fake.KingdomRequests, r => r.Kid == 2585);
    }

    [Fact]
    public async Task Unknown_kingdom_is_refused_and_nothing_is_saved()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(MightPulseStatus.NotFound);
        var player = await PlayerAsync(f);

        Assert.Equal("/account?r=homekingdom#acct-home", SignInFlowTests.Loc(await SaveAsync(player, "999999")));
        Assert.Equal("/account?r=homekingdom#acct-home", SignInFlowTests.Loc(await SaveAsync(player, "abc")));
        Assert.Null(await StoredAsync(f, player.UserId!.Value));
    }

    [Fact]
    public async Task Unknown_alliance_tag_is_refused()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Alliance.Result = new MightPulseResult<AllianceDto>(MightPulseStatus.NotFound);
        var player = await PlayerAsync(f);

        Assert.Equal("/account?r=homealliance#acct-home", SignInFlowTests.Loc(await SaveAsync(player, "1241", "NOPE")));
        Assert.Null(await StoredAsync(f, player.UserId!.Value));
    }

    [Fact]
    public async Task Saving_still_works_when_the_api_cannot_check()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Kingdom.Result = new MightPulseResult<KingdomDetailDto>(MightPulseStatus.Unavailable);
        var player = await PlayerAsync(f);

        Assert.Equal("/account?r=home#acct-home", SignInFlowTests.Loc(await SaveAsync(player, "1241")));
        Assert.Equal((1241, (string?)null), await StoredAsync(f, player.UserId!.Value));
    }

    [Fact]
    public async Task Clearing_returns_the_player_to_the_site_home()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f, 2585);
        var player = await PlayerAsync(f);
        await SaveAsync(player, "1241");

        var res = await player.PostFormAsync("/account", "/account/home", new() { ["clear"] = "true" });
        Assert.Equal("/account?r=homecleared#acct-home", SignInFlowTests.Loc(res));
        Assert.Null(await StoredAsync(f, player.UserId!.Value));
        Assert.Equal("/kvk/2585", SignInFlowTests.Loc(await player.GetAsync("/kvk")));
    }

    [Fact]
    public async Task Players_own_kingdom_opens_even_when_browsing_other_kingdoms_is_limited()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f, 2585);
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("kingdom.browse-other", "owner");
        var player = await PlayerAsync(f);
        await SaveAsync(player, "1241");

        Assert.DoesNotContain("data-feature-gate", await (await player.GetAsync("/kingdoms/1241")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("data-feature-gate", await (await player.GetAsync("/kingdoms/2585")).Content.ReadAsStringAsync());
        var other = await player.GetAsync("/kingdoms/1242");
        Assert.True(other.StatusCode == HttpStatusCode.NotFound || (await other.Content.ReadAsStringAsync()).Contains("data-feature-gate"));
    }

    [Fact]
    public async Task Saving_a_home_requires_sign_in()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var res = await new UserSession(f).PostFormAsync("/signin", "/account/home", new() { ["kingdom"] = "1241" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin?returnUrl=", SignInFlowTests.Loc(res));
    }
}
