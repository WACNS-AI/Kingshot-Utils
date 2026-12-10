using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>"Your player": an account links its own governor ID (not verified), and Home opens with it.</summary>
public class GovernorLinkTests
{
    private const string Gid = "183828662"; // player_full.json

    private static SiteFactory NewSite(FakeMightPulseClient fake)
    {
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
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

    private static Task SiteHome(SiteFactory f) =>
        f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 1241 });

    private static Task<UserSession> SignInAsync(SiteFactory f, string key = "link-user") =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", key, name: "Link " + key));

    private static Task<HttpResponseMessage> LinkAsync(UserSession s, string id) =>
        s.PostFormAsync("/account", "/account/player", new() { ["governorId"] = id });

    private static Task<GovernorLink?> StoredAsync(SiteFactory f, long userId) =>
        f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(userId);

    /// <summary>The "My player" card of Home (S9-a): from its marker to the end of its card.</summary>
    private static string YouBlock(string html) => html.Split("data-section=\"my-player\"")[1].Split("</section>")[0];

    [Fact]
    public async Task Linking_stores_the_id_and_home_opens_with_the_player()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f);

        var res = await LinkAsync(player, Gid);
        Assert.Equal("/account?r=player#acct-player", SignInFlowTests.Loc(res));
        Assert.Equal(Gid, (await StoredAsync(f, player.UserId!.Value))?.GovernorId);

        var account = await (await player.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-player=\"linked\"", account);
        Assert.Contains($"data-account-player-id=\"{Gid}\"", account);

        var homeRes = await player.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, homeRes.StatusCode);
        var you = YouBlock(await homeRes.Content.ReadAsStringAsync());
        Assert.Contains($"href=\"/players/{Gid}\"", you);
        Assert.DoesNotContain("erified", you); // "Your player", never "verified"
    }

    [Fact]
    public async Task Home_without_a_link_invites_signed_in_players_only()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f);

        var home = await (await player.GetAsync("/")).Content.ReadAsStringAsync();
        // No player yet: the first run (one field) takes the place of My player; a visitor who is not signed in gets neither.
        Assert.DoesNotContain("data-section=\"my-player\"", home);
        Assert.Contains("data-first-run-form", home);
        var signedOut = await (await new UserSession(f).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-first-run", signedOut);
    }

    [Fact]
    public async Task An_id_another_account_holds_is_refused_and_not_taken()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var first = await SignInAsync(f, "first");
        var second = await SignInAsync(f, "second");
        await LinkAsync(first, Gid);

        Assert.Equal($"/account?r=playerheld&id={Gid}#acct-player", SignInFlowTests.Loc(await LinkAsync(second, Gid)));
        Assert.Null(await StoredAsync(f, second.UserId!.Value));
        Assert.Equal(Gid, (await StoredAsync(f, first.UserId!.Value))?.GovernorId);
    }

    [Fact]
    public async Task Linking_again_replaces_the_old_id_and_frees_it()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var first = await SignInAsync(f, "first");
        var second = await SignInAsync(f, "second");
        await LinkAsync(first, Gid);
        await LinkAsync(first, "12345678");

        Assert.Equal("12345678", (await StoredAsync(f, first.UserId!.Value))?.GovernorId);
        Assert.Equal("/account?r=player#acct-player", SignInFlowTests.Loc(await LinkAsync(second, Gid)));
    }

    [Fact]
    public async Task Bad_or_unknown_ids_are_refused_and_nothing_is_saved()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        var player = await SignInAsync(f);

        Assert.Equal("/account?r=playerid#acct-player", SignInFlowTests.Loc(await LinkAsync(player, "12ab")));
        fake.Player.Result = new MightPulseResult<PlayerDto>(MightPulseStatus.NotFound);
        Assert.Equal("/account?r=playernotfound#acct-player", SignInFlowTests.Loc(await LinkAsync(player, "99999999")));
        Assert.Null(await StoredAsync(f, player.UserId!.Value));
    }

    [Fact]
    public async Task Linking_still_works_when_the_api_cannot_check()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Player.Result = new MightPulseResult<PlayerDto>(MightPulseStatus.Unavailable);
        var player = await SignInAsync(f);

        Assert.Equal("/account?r=player#acct-player", SignInFlowTests.Loc(await LinkAsync(player, Gid)));
        Assert.Equal(Gid, (await StoredAsync(f, player.UserId!.Value))?.GovernorId);
    }

    [Fact]
    public async Task Unlinking_clears_the_player()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var player = await SignInAsync(f);
        await LinkAsync(player, Gid);

        var res = await player.PostFormAsync("/account", "/account/player", new() { ["clear"] = "true" });
        Assert.Equal("/account?r=playercleared#acct-player", SignInFlowTests.Loc(res));
        Assert.Null(await StoredAsync(f, player.UserId!.Value));
    }

    [Fact]
    public async Task Home_counts_the_active_gift_codes_not_yet_redeemed_for_the_player()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var codes = f.Services.GetRequiredService<GiftCodeStore>();
        await codes.AddByOwnerAsync("LINKONE", null);
        await codes.AddByOwnerAsync("LINKTWO", null);
        var redeemed = (await codes.FindAsync("LINKONE"))!.Id;
        await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                """
                INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc)
                VALUES (@redeemed, @gid, 'success', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
                """,
                new { redeemed, gid = Gid }
            );
        var player = await SignInAsync(f);
        await LinkAsync(player, Gid);

        var home = await (await player.GetAsync("/")).Content.ReadAsStringAsync();
        // The gift card stands on the shared builder now: a linked player who is not registered for auto-redeem sees the active count and the way to register.
        Assert.Contains("id=\"gift-card\"", home);
        Assert.Contains("data-gift-state=\"notregistered\"", home);
    }

    [Fact]
    public async Task Linking_requires_sign_in()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var res = await new UserSession(f).PostFormAsync("/signin", "/account/player", new() { ["governorId"] = Gid });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin?returnUrl=", SignInFlowTests.Loc(res));
    }

    [Fact]
    public async Task Deleting_the_account_frees_the_id()
    {
        using var f = NewSite(new FakeMightPulseClient());
        var player = await SignInAsync(f);
        await LinkAsync(player, Gid);

        await player.PostFormAsync("/account", "/account/delete", new());
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().HolderOfAsync(Gid));
    }
}
