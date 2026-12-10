using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Home;

/// <summary>
/// Home's first run (S9-a): a signed-in visitor with no linked player gets one field; <c>POST /home/link</c> links an ID through the flow Account uses,
/// sends a name back to Home to pick from (a name never links by itself), and every result comes back as a whitelisted flag.
/// </summary>
public class HomeFirstRunTests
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

    private static Task<UserSession> SignInAsync(SiteFactory f, string key) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", key, name: "First " + key));

    private static Task<HttpResponseMessage> LinkAsync(UserSession s, string? q) =>
        s.PostFormAsync("/", "/home/link", new() { ["q"] = q ?? "" });

    private static async Task<string> HomeAsync(UserSession s) => await (await s.GetAsync("/")).Content.ReadAsStringAsync();

    [Fact]
    public async Task A_signed_in_visitor_with_no_player_sees_the_one_field_and_a_signed_out_visitor_does_not()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f, "first-run");

        var html = await HomeAsync(player);
        Assert.Contains("data-home-mode=\"firstrun\"", html);
        Assert.Contains("data-first-run-form", html);
        Assert.Contains("action=\"/home/link\"", html);
        Assert.Contains("data-me-field=\"governorId\"", html);
        Assert.DoesNotContain("data-section=\"my-player\"", html);

        var signedOut = await HomeAsync(new UserSession(f));
        Assert.DoesNotContain("data-first-run", signedOut);
        Assert.DoesNotContain("action=\"/home/link\"", signedOut);
    }

    [Fact]
    public async Task An_id_links_the_player_and_the_next_view_is_the_command_with_the_linked_notice()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f, "linker");

        var res = await LinkAsync(player, " 183 828 662 ");
        Assert.Equal("/?linked=1", SignInFlowTests.Loc(res));
        Assert.Equal(Gid, (await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value))?.GovernorId);

        var html = await (await player.GetAsync("/?linked=1")).Content.ReadAsStringAsync();
        Assert.Contains("data-home-mode=\"command\"", html);
        Assert.Contains("data-section=\"my-player\"", html);
        Assert.Contains("This is your command now.", html);
        Assert.DoesNotContain("data-first-run", html);
    }

    [Fact]
    public async Task An_empty_field_and_a_malformed_number_come_back_with_their_flag()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f, "bad-input");

        Assert.Equal("/?link=empty", SignInFlowTests.Loc(await LinkAsync(player, "   ")));
        Assert.Equal("/?link=invalid", SignInFlowTests.Loc(await LinkAsync(player, "123")));
        Assert.Contains("Enter your governor ID or in-game name.", await (await player.GetAsync("/?link=empty")).Content.ReadAsStringAsync());
        Assert.Contains("is not a governor ID", await (await player.GetAsync("/?link=invalid")).Content.ReadAsStringAsync());
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value));
    }

    [Fact]
    public async Task An_id_the_game_does_not_know_says_so_with_the_number_and_links_nothing()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Player.Returns(MightPulseStatus.NotFound);
        await SiteHome(f);
        var player = await SignInAsync(f, "unknown-id");

        var res = await LinkAsync(player, "999999999");
        Assert.Equal("/?link=notfound&id=999999999", SignInFlowTests.Loc(res));
        var html = await (await player.GetAsync("/?link=notfound&id=999999999")).Content.ReadAsStringAsync();
        Assert.Contains("We could not find player 999999999.", html);
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value));
    }

    [Fact]
    public async Task An_id_the_game_cannot_check_right_now_is_linked_anyway_and_says_so()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        fake.Player.Returns(MightPulseStatus.Unavailable);
        await SiteHome(f);
        var player = await SignInAsync(f, "api-down");

        Assert.Equal("/?linked=1&check=later", SignInFlowTests.Loc(await LinkAsync(player, Gid)));
        var html = await (await player.GetAsync("/?linked=1&check=later")).Content.ReadAsStringAsync();
        Assert.Contains("We linked it and will read it tonight.", html);
        Assert.Equal(Gid, (await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value))?.GovernorId);
    }

    [Fact]
    public async Task An_id_another_account_holds_is_refused_with_the_claim_link()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var first = await SignInAsync(f, "holder");
        var second = await SignInAsync(f, "latecomer");
        Assert.Equal("/?linked=1", SignInFlowTests.Loc(await LinkAsync(first, Gid)));

        Assert.Equal($"/?link=held&id={Gid}", SignInFlowTests.Loc(await LinkAsync(second, Gid)));
        var html = await (await second.GetAsync($"/?link=held&id={Gid}")).Content.ReadAsStringAsync();
        Assert.Contains("Another account already holds this player.", html);
        Assert.Contains($"href=\"/account/claim?id={Gid}\"", html);
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(second.UserId!.Value));
    }

    [Fact]
    public async Task A_name_never_links_by_itself_and_with_no_match_says_so()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f, "by-name");

        var res = await LinkAsync(player, "Nobody Here");
        Assert.Equal("/?link=pick&q=Nobody%20Here", SignInFlowTests.Loc(res));
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value));

        var html = await (await player.GetAsync("/?link=pick&q=Nobody%20Here")).Content.ReadAsStringAsync();
        Assert.Contains("No player we know matches", html);
        Assert.DoesNotContain("data-first-run-picks", html);
    }

    [Fact]
    public async Task An_unknown_flag_in_the_query_string_is_ignored()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        var player = await SignInAsync(f, "forged-flag");

        var html = await (await player.GetAsync("/?link=<script>&linked=2&check=later&id=x")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("This is your command now.", html);
    }

    [Fact]
    public async Task First_run_switched_off_sends_the_player_to_the_account_page_and_refuses_the_post()
    {
        using var f = NewSite(new FakeMightPulseClient());
        await SiteHome(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync(HomeSettings.FirstRunEnabled.Key, "false", "test");
        var player = await SignInAsync(f, "switched-off");

        var html = await HomeAsync(player);
        Assert.DoesNotContain("data-first-run-form", html);
        Assert.Contains("href=\"/account#acct-player\"", html);
        Assert.Equal("/", SignInFlowTests.Loc(await LinkAsync(player, Gid)));
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(player.UserId!.Value));
    }
}
