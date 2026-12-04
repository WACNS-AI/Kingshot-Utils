using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

public class AccountPageTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static Task<UserAccount?> LoadAsync(SiteFactory f, long id) => f.Services.GetRequiredService<AccountService>().GetAsync(id);

    [Fact]
    public async Task Account_page_requires_sign_in()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/account");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/signin?returnUrl=%2Faccount", Loc(res));
    }

    [Theory]
    [InlineData("/account/link/Google")]
    [InlineData("/account/unlink/Google")]
    [InlineData("/account/primary-email/Google")]
    [InlineData("/account/delete")]
    public async Task Account_actions_require_sign_in(string url)
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google");
        var res = await new UserSession(f).PostFormAsync("/signin", url);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin?returnUrl=", Loc(res));
    }

    [Fact]
    public async Task Account_page_shows_name_email_and_logins()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1", "a@example.com", true, "Ada Lovelace"));
        var html = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("Ada Lovelace", html);
        Assert.Contains("a@example.com", html);
        Assert.Contains("data-login=\"Google\"", html);
    }

    [Fact]
    public async Task Avatar_is_rendered_only_for_https_urls()
    {
        using var f = NewFactory();
        var ok = await UserSession.SignedInAsync(f, Id("Google", "g1", avatar: "https://lh3.example.com/a.png"));
        Assert.Contains("src=\"https://lh3.example.com/a.png\"", await (await ok.GetAsync("/account")).Content.ReadAsStringAsync());

        foreach (
            var (key, bad) in new[]
            {
                ("g2", "http://insecure.example/a.png"),
                ("g3", "javascript:alert(1)"),
                ("g4", "//proto-relative.example/a.png"),
                ("g5", "data:image/png;base64,AAAA"),
            }
        )
        {
            var s = await UserSession.SignedInAsync(f, Id("Google", key, avatar: bad));
            var html = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
            Assert.DoesNotContain("<img class=\"avatar", html); // the header logo is an <img>; no avatar picture is
            Assert.Contains("data-avatar-initials", html);
        }
    }

    [Fact]
    public async Task Link_from_account_page_starts_a_link_challenge()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        var page = await (await s.GetAsync("/account")).Content.ReadAsStringAsync();
        Assert.Contains("action=\"/account/link/Discord\"", page);
        Assert.DoesNotContain("action=\"/account/link/Google\"", page); // already linked
        Assert.DoesNotContain("action=\"/account/link/Facebook\"", page); // not enabled

        var res = await s.PostFormAsync("/account", "/account/link/Discord");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("https://discord.com/", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Link_for_disabled_provider_returns_404()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        Assert.Equal(HttpStatusCode.NotFound, (await s.PostFormAsync("/account", "/account/link/Discord")).StatusCode);
    }

    [Fact]
    public async Task Link_from_account_page_adds_second_provider()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await s.ExternalAsync(Id("Discord", "d1", name: "Disc Name"), returnUrl: "/account", link: s.UserId);

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/account?r=linked", Loc(res));
        var user = await LoadAsync(f, s.UserId!.Value);
        Assert.Equal(["Discord", "Google"], user!.Logins.Select(l => l.Provider).Order().ToArray());
        Assert.Equal(1, await UserCountAsync(f)); // linked, not a second account
        Assert.Contains("data-account-done=\"linked\"", await (await s.GetAsync("/account?r=linked")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Link_callback_for_identity_on_another_account_is_reported()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(Id("Discord", "d1"));
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await s.ExternalAsync(Id("Discord", "d1"), link: s.UserId);

        var res = await s.GetAsync("/signin/callback");

        Assert.Equal("/account?r=other", Loc(res));
        Assert.Contains("data-account-error=\"other\"", await (await s.GetAsync("/account?r=other")).Content.ReadAsStringAsync());
        Assert.Single((await LoadAsync(f, s.UserId!.Value))!.Logins);
    }

    [Fact]
    public async Task Link_callback_for_someone_elses_account_is_refused()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var victim = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var attacker = await UserSession.SignedInAsync(f, Id("Google", "g2"));
        await attacker.ExternalAsync(Id("Discord", "d9"), link: victim.UserId); // not the signed-in account

        var res = await attacker.GetAsync("/signin/callback");

        Assert.Equal("/account?r=linkfailed", Loc(res));
        Assert.Single((await LoadAsync(f, victim.UserId!.Value))!.Logins);
    }

    [Fact]
    public async Task Link_callback_without_a_site_cookie_is_refused()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var owner = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var anon = new UserSession(f);
        await anon.ExternalAsync(Id("Discord", "d9"), link: owner.UserId);

        var res = await anon.GetAsync("/signin/callback");

        Assert.Equal("/account?r=linkfailed", Loc(res));
        Assert.Single((await LoadAsync(f, owner.UserId!.Value))!.Logins);
    }

    [Fact]
    public async Task Unlink_removes_a_provider_when_another_remains()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        await s.ExternalAsync(Id("Discord", "d1"), link: s.UserId);
        await s.GetAsync("/signin/callback");

        var res = await s.PostFormAsync("/account", "/account/unlink/Discord");

        Assert.Equal("/account?r=unlinked", Loc(res));
        Assert.Equal("Google", Assert.Single((await LoadAsync(f, s.UserId!.Value))!.Logins).Provider);
    }

    [Fact]
    public async Task Unlink_last_provider_shows_error()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));

        var res = await s.PostFormAsync("/account", "/account/unlink/Google");

        Assert.Equal("/account?r=lastlogin", Loc(res));
        var html = await (await s.GetAsync("/account?r=lastlogin")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-error=\"lastlogin\"", html);
        Assert.Single((await LoadAsync(f, s.UserId!.Value))!.Logins);
        Assert.DoesNotContain("action=\"/account/unlink/Google\"", html); // no remove button for the only login
    }

    [Fact]
    public async Task Unknown_result_codes_are_ignored()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var html = await (await s.GetAsync("/account?r=%3Cscript%3E")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-account-error", html);
        Assert.DoesNotContain("data-account-done", html);
    }

    [Fact]
    public async Task Primary_email_can_be_switched_to_a_linked_logins_email()
    {
        using var f = NewFactory();
        await EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1", "first@example.com", true));
        await s.ExternalAsync(Id("Discord", "d1", "second@example.com", false), link: s.UserId);
        await s.GetAsync("/signin/callback");
        Assert.Equal("first@example.com", (await LoadAsync(f, s.UserId!.Value))!.Email);

        var res = await s.PostFormAsync("/account", "/account/primary-email/Discord");

        Assert.Equal("/account?r=primary", Loc(res));
        Assert.Equal("second@example.com", (await LoadAsync(f, s.UserId.Value))!.Email);
    }

    [Fact]
    public async Task Primary_email_from_a_login_without_one_is_reported()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        var res = await s.PostFormAsync("/account", "/account/primary-email/Google");
        Assert.Equal("/account?r=noemail", Loc(res));
    }

    [Fact]
    public async Task Delete_account_signs_out_and_removes_user()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "g1"));
        Assert.Equal(1, await UserCountAsync(f));

        var res = await s.PostFormAsync("/account", "/account/delete");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", Loc(res));
        Assert.False(s.HasCookie(UserSession.UserCookie));
        Assert.Equal(0, await UserCountAsync(f));
    }

    [Fact]
    public async Task Layout_offers_sign_in_when_a_provider_is_enabled_and_account_menu_when_signed_in()
    {
        using var f = NewFactory();
        var anon = new UserSession(f);
        Assert.DoesNotContain("data-account-menu", await (await anon.GetAsync("/")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("data-signin-link", await (await anon.GetAsync("/")).Content.ReadAsStringAsync()); // nothing to sign in with yet

        await EnableAsync(f, "Google");
        Assert.Contains("data-signin-link", await (await anon.GetAsync("/")).Content.ReadAsStringAsync());

        var s = await UserSession.SignedInAsync(f, Id("Google", "g1", name: "Ada"));
        var html = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-menu", html);
        Assert.DoesNotContain("data-signin-link", html);
        Assert.Contains("action=\"/signout\"", html);
    }

    [Fact]
    public async Task Admin_cookie_alone_does_not_count_as_a_site_account()
    {
        using var f = NewFactory();
        var owner = await Kingshot_Utils.Tests.Admin.AdminSession.SignedInAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await owner.GetAsync("/account")).StatusCode);
    }
}
