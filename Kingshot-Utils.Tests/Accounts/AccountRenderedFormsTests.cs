using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

/// <summary>
/// Every form of the account page, posted the way the page renders it (its own token, hidden fields and names), with the
/// effect read back. A form whose field was renamed or dropped in a redesign would post nothing and these fail.
/// </summary>
public class AccountRenderedFormsTests
{
    private const string Gid = "183828662"; // player_full.json

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[64]];

    private static SiteFactory NewFactory()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));
        fake.Kingdom.Returns(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"));
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        return TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
    }

    private static async Task<string> PageAsync(UserSession s, string path = "/account") =>
        await (await s.GetAsync(path)).Content.ReadAsStringAsync();

    [Fact]
    public async Task Player_form_saves_the_id_and_its_clear_form_removes_it()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        var save = RenderedForm.One(await PageAsync(s), "/account/player");
        Assert.Equal(["governorId"], save.Offered);
        var saved = await save.SubmitAsync(s, RenderedForm.Changes(("governorId", Gid)));
        Assert.Equal("/account?r=player#acct-player", Loc(saved));
        Assert.Equal(Gid, (await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(s.UserId!.Value))?.GovernorId);

        var page = await PageAsync(s);
        Assert.Contains($"data-account-player-id=\"{Gid}\"", page);
        var forms = RenderedForm.With(page, "/account/player");
        Assert.Equal(2, forms.Count);
        var clear = forms.Single(x => x.Offered.Contains("clear"));
        Assert.Equal("true", clear.ValueOf("clear"));
        Assert.Equal("/account?r=playercleared#acct-player", Loc(await clear.SubmitAsync(s)));
        Assert.Null(await f.Services.GetRequiredService<GovernorLinkStore>().GetAsync(s.UserId.Value));
    }

    [Fact]
    public async Task Home_form_saves_kingdom_and_tag_and_its_clear_form_removes_them()
    {
        using var f = NewFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 2585 });
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        var save = RenderedForm.One(await PageAsync(s), "/account/home");
        Assert.Equal(["kingdom", "tag"], save.Offered);
        var saved = await save.SubmitAsync(s, RenderedForm.Changes(("kingdom", "1241"), ("tag", "")));
        Assert.Equal("/account?r=home#acct-home", Loc(saved));
        using var scope = f.Services.CreateScope();
        var homes = scope.ServiceProvider.GetRequiredService<UserHomeStore>();
        var stored = await homes.GetAsync(s.UserId!.Value);
        Assert.Equal(1241, stored?.Kid);

        var page = await PageAsync(s);
        Assert.Contains("data-account-home=\"own\"", page);
        var clear = RenderedForm.With(page, "/account/home").Single(x => x.Offered.Contains("clear"));
        Assert.Equal("/account?r=homecleared#acct-home", Loc(await clear.SubmitAsync(s)));
        Assert.Null(await homes.GetAsync(s.UserId.Value));
    }

    [Fact]
    public async Task Login_forms_make_primary_unlink_and_link_work()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord", "Facebook");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1", "first@example.com", true));
        await s.ExternalAsync(Id("Discord", "d1", "second@example.com", false), link: s.UserId);
        await s.GetAsync("/signin/callback");
        var account = f.Services.GetRequiredService<AccountService>();

        var page = await PageAsync(s);
        var primary = RenderedForm.One(page, "/account/primary-email/Discord");
        Assert.Equal("/account?r=primary", Loc(await primary.SubmitAsync(s)));
        Assert.Equal("second@example.com", (await account.GetAsync(s.UserId!.Value))!.Email);

        // The link form for a provider not yet linked starts that provider's sign-in.
        var link = RenderedForm.One(await PageAsync(s), "/account/link/Facebook");
        var started = await link.SubmitAsync(s);
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        Assert.StartsWith("https://www.facebook.com/", started.Headers.Location!.ToString());

        var unlink = RenderedForm.One(await PageAsync(s), "/account/unlink/Discord");
        Assert.True(unlink.InsideConfirm, "unlinking asks first");
        Assert.Equal("/account?r=unlinked", Loc(await unlink.SubmitAsync(s)));
        Assert.Equal("Google", Assert.Single((await account.GetAsync(s.UserId.Value))!.Logins).Provider);
    }

    [Fact]
    public async Task Delete_form_asks_first_and_removes_the_account()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        var delete = RenderedForm.One(await PageAsync(s), "/account/delete");
        Assert.True(delete.InsideConfirm, "deleting the account asks first");
        var res = await delete.SubmitAsync(s);

        Assert.Equal("/", Loc(res));
        Assert.Equal(0, await UserCountAsync(f));
    }

    [Fact]
    public async Task Withdraw_form_of_an_open_claim_withdraws_it()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var claims = f.Services.GetRequiredService<GovernorClaimStore>();
        var claim = await claims.CreateAsync(Gid, s.UserId!.Value, null, null, Png, "image/png");

        var page = await PageAsync(s, "/account?claims=1");
        var withdraw = RenderedForm.One(page, $"/account/claim/{claim!.Id}/withdraw");
        Assert.True(withdraw.InsideConfirm, "Withdraw asks before it acts: the first press only opens the confirm");
        Assert.Equal("/account?r=withdrawn#acct-claims", Loc(await withdraw.SubmitAsync(s)));
        Assert.Equal(GovernorClaimStatus.Withdrawn, (await claims.GetAsync(claim.Id))!.Status);
    }
}
