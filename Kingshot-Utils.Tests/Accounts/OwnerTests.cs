using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Accounts;

public class OwnerTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static ExternalIdentity Id(string key) => SignInFlowTests.Id("Google", key, name: "Player " + key);

    private static string Loc(HttpResponseMessage res) => SignInFlowTests.Loc(res);

    private static Task<HttpResponseMessage> Claim(UserSession s, string password) =>
        s.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = password });

    private static Task<long> OwnerCountAsync(SiteFactory f) =>
        f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_roles ur JOIN roles r ON r.id = ur.role_id WHERE r.role_key = 'owner'")!;

    [Fact]
    public async Task Signed_in_user_without_owner_sees_claim_form_when_no_owner_exists()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));

        var admin = await s.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
        Assert.Equal("/admin/claim", Loc(admin));

        var page = await s.GetAsync("/admin/claim");
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("data-claim-form", html);
        Assert.Contains("name=\"password\"", html);
        Assert.Contains("name=\"__RequestVerificationToken\"", html);
    }

    [Fact]
    public async Task Sign_out_clears_the_break_glass_cookie_too()
    {
        using var f = NewFactory();
        await SignInFlowTests.EnableAsync(f, "Google");
        var s = await UserSession.SignedInAsync(f, Id("g1"));
        Assert.Equal(
            HttpStatusCode.Redirect,
            (await s.PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = AdminSession.OwnerPassword })).StatusCode
        );
        Assert.Contains("data-claim-prompt", await (await s.GetAsync("/admin")).Content.ReadAsStringAsync());

        var res = await s.PostFormAsync("/account", "/signout");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var home = await (await s.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-admin-link", home);
        Assert.Contains("data-signin-link", home);
        var admin = await s.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
        Assert.Contains("/signin", Loc(admin));
    }

    [Fact]
    public async Task Account_holding_a_break_glass_cookie_can_still_claim_and_is_prompted_on_admin()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));
        var login = await s.PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var admin = await s.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.Contains("data-claim-prompt", await admin.Content.ReadAsStringAsync());

        var page = await s.GetAsync("/admin/claim");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("data-claim-form", await page.Content.ReadAsStringAsync());

        var res = await Claim(s, AdminSession.OwnerPassword);
        Assert.Equal("/admin", Loc(res));
        var accounts = f.Services.GetRequiredService<AccountService>();
        Assert.True(await accounts.IsOwnerAsync(s.UserId!.Value));
        Assert.DoesNotContain("data-claim-prompt", await (await s.GetAsync("/admin")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Claim_by_a_missing_or_banned_account_is_not_allowed_rather_than_an_error()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));
        var accounts = f.Services.GetRequiredService<AccountService>();

        Assert.Equal(ClaimOwnerResult.NotAllowed, await accounts.ClaimOwnerAsync(999999));
        await accounts.SetBannedAsync(s.UserId!.Value, true);
        Assert.Equal(ClaimOwnerResult.NotAllowed, await accounts.ClaimOwnerAsync(s.UserId.Value));
        Assert.False(await accounts.OwnerExistsAsync());
    }

    [Fact]
    public async Task Anonymous_visitor_to_claim_goes_to_signin()
    {
        using var f = NewFactory();
        var res = await new UserSession(f).GetAsync("/admin/claim");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin", Loc(res));
    }

    [Fact]
    public async Task Claim_with_correct_password_grants_owner_role()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));
        var accounts = f.Services.GetRequiredService<AccountService>();
        Assert.False(await accounts.OwnerExistsAsync());

        var res = await Claim(s, AdminSession.OwnerPassword);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/admin", Loc(res));
        Assert.True(await accounts.OwnerExistsAsync());
        Assert.Equal(["user", "owner"], (await accounts.GetAsync(s.UserId!.Value))!.Roles);
        // The cookie was re-issued, so the role works at once.
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Claim_with_wrong_password_refused_and_throttled()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));

        var wrong = await Claim(s, "nope");
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("data-login-error", await wrong.Content.ReadAsStringAsync());
        Assert.False(await f.Services.GetRequiredService<AccountService>().OwnerExistsAsync());

        for (var i = 0; i < 4; i++)
            await Claim(s, "wrong-" + i);

        var locked = await Claim(s, AdminSession.OwnerPassword);
        Assert.Contains("data-login-locked", await locked.Content.ReadAsStringAsync());
        Assert.False(await f.Services.GetRequiredService<AccountService>().OwnerExistsAsync());
    }

    [Fact]
    public async Task Claim_form_absent_once_owner_exists()
    {
        using var f = NewFactory();
        var first = await UserSession.SignedInAsync(f, Id("g1"));
        var second = await UserSession.SignedInAsync(f, Id("g2"));
        await Claim(first, AdminSession.OwnerPassword);

        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync("/admin/claim")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await second.PostFormAsync("/account", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword })).StatusCode
        );
        Assert.Equal(HttpStatusCode.Forbidden, (await second.GetAsync("/admin")).StatusCode);
        Assert.Equal(1, await OwnerCountAsync(f));

        // The owner is sent on to the admin area instead.
        Assert.Equal("/admin", Loc(await first.GetAsync("/admin/claim")));
    }

    [Fact]
    public async Task Anonymous_admin_redirects_to_signin_which_has_no_owner_link()
    {
        using var f = NewFactory();
        var s = new UserSession(f);

        var res = await s.GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var target = new Uri(new Uri("http://localhost"), Loc(res));
        Assert.Equal("/signin", target.AbsolutePath);
        Assert.Contains("returnUrl=%2Fadmin", target.Query);

        var html = await (await s.GetAsync("/signin")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-break-glass", html);
        Assert.DoesNotContain("href=\"/admin/login\"", html);

        var login = await (await s.GetAsync("/admin/login")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/signin\"", login);
    }

    [Fact]
    public async Task Break_glass_password_login_still_reaches_admin()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Admin_cookie_visitor_sees_admin_link_not_sign_in_on_public_pages()
    {
        using var f = new SiteFactory();
        await SignInFlowTests.EnableAsync(f, "Google");
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-link", html);
        Assert.Contains("data-nav=\"admin\"", html); // in the main top menu too
        Assert.DoesNotContain("data-signin-link", html);

        var anon = await (await new AdminSession(f).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("data-signin-link", anon);
        Assert.DoesNotContain("data-admin-link", anon);
        Assert.DoesNotContain("data-nav=\"admin\"", anon);
    }

    [Fact]
    public async Task Transfer_moves_owner_role_and_old_owner_keeps_user_role()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        var oldOwner = await UserSession.SignedInAsync(f, Id("g1"));
        var newOwner = await UserSession.SignedInAsync(f, Id("g2"));
        var accounts = f.Services.GetRequiredService<AccountService>();
        await Claim(oldOwner, AdminSession.OwnerPassword);
        Assert.Equal(HttpStatusCode.OK, (await oldOwner.GetAsync("/admin")).StatusCode);

        await accounts.TransferOwnerAsync(oldOwner.UserId!.Value, newOwner.UserId!.Value);

        Assert.Equal(["user"], (await accounts.GetAsync(oldOwner.UserId.Value))!.Roles);
        Assert.Equal(["user", "owner"], (await accounts.GetAsync(newOwner.UserId.Value))!.Roles);
        Assert.Equal(1, await OwnerCountAsync(f));

        // Both cookies pick up the change at the next five-minute check, without signing in again.
        clock.Advance(TimeSpan.FromMinutes(6));
        // The transfer rotated the former owner's stamp, so that session is signed out (sent to sign-in) rather than kept as a plain user.
        Assert.Equal(HttpStatusCode.Redirect, (await oldOwner.GetAsync("/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await newOwner.GetAsync("/admin")).StatusCode);
    }

    [Fact]
    public async Task Transfer_refuses_a_sender_who_is_not_the_owner()
    {
        using var f = NewFactory();
        var a = await UserSession.SignedInAsync(f, Id("g1"));
        var b = await UserSession.SignedInAsync(f, Id("g2"));
        var accounts = f.Services.GetRequiredService<AccountService>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.TransferOwnerAsync(a.UserId!.Value, b.UserId!.Value));
        await Claim(a, AdminSession.OwnerPassword);
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.TransferOwnerAsync(b.UserId!.Value, a.UserId!.Value));
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.TransferOwnerAsync(a.UserId!.Value, a.UserId!.Value));
        await Assert.ThrowsAsync<InvalidOperationException>(() => accounts.TransferOwnerAsync(a.UserId!.Value, 999999));
        Assert.Equal(1, await OwnerCountAsync(f));
        Assert.Contains("owner", (await accounts.GetAsync(a.UserId!.Value))!.Roles);
    }

    [Fact]
    public async Task Owner_cannot_be_banned_or_deleted()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("g1"));
        var accounts = f.Services.GetRequiredService<AccountService>();
        await Claim(s, AdminSession.OwnerPassword);
        var id = s.UserId!.Value;

        await Assert.ThrowsAsync<OwnerProtectedException>(() => accounts.SetBannedAsync(id, true));
        await Assert.ThrowsAsync<OwnerProtectedException>(() => accounts.DeleteAsync(id));
        var user = await accounts.GetAsync(id);
        Assert.NotNull(user);
        Assert.Null(user.BannedUtc);

        // The self-service delete button refuses too, with a message.
        var res = await s.PostFormAsync("/account", "/account/delete");
        Assert.Equal("/account?r=owner", Loc(res));
        Assert.NotNull(await accounts.GetAsync(id));
        var html = await (await s.GetAsync("/account?r=owner")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-error=\"owner\"", html);

        // A non-owner can still be banned and deleted.
        var other = await UserSession.SignedInAsync(f, Id("g2"));
        await accounts.SetBannedAsync(other.UserId!.Value, true);
        await accounts.DeleteAsync(other.UserId.Value);
        Assert.Null(await accounts.GetAsync(other.UserId.Value));
    }

    [Fact]
    public async Task Parallel_claims_produce_exactly_one_owner()
    {
        using var f = NewFactory();
        var accounts = f.Services.GetRequiredService<AccountService>();
        var ids = new List<long>();
        for (var i = 0; i < 8; i++)
            ids.Add((await UserSession.SignedInAsync(f, Id("p" + i))).UserId!.Value);

        var results = await Task.WhenAll(ids.Select(id => Task.Run(() => accounts.ClaimOwnerAsync(id))));

        Assert.Equal(1, results.Count(r => r == ClaimOwnerResult.Claimed));
        Assert.Equal(7, results.Count(r => r == ClaimOwnerResult.OwnerAlreadyExists));
        Assert.Equal(1, await OwnerCountAsync(f));
    }

    // ---- carried fix: a failed provider link lands on /account, not /signin ----
    [Fact]
    public async Task Cancelled_or_failed_link_goes_to_account_with_a_code_and_sign_in_keeps_its_own()
    {
        var options = new OAuthOptions();
        ProviderSignInEvents.Attach(options);
        var scheme = new AuthenticationScheme("Google", "Google", typeof(AuthenticationHandler<OAuthOptions>));

        async Task<string> Run(bool link, bool denied)
        {
            var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
            var props = new AuthenticationProperties();
            if (link)
                props.Items["link"] = "7";
            if (denied)
            {
                await options.Events.OnAccessDenied(new AccessDeniedContext(http, scheme, options) { Properties = props });
            }
            else
            {
                await options.Events.OnRemoteFailure(
                    new RemoteFailureContext(http, scheme, options, new Exception("x")) { Properties = props }
                );
            }

            return http.Response.Headers.Location.ToString();
        }

        Assert.Equal("/account?r=linkdenied", await Run(link: true, denied: true));
        Assert.Equal("/account?r=linkfailed", await Run(link: true, denied: false));
        Assert.Equal("/signin?error=denied", await Run(link: false, denied: true));
        Assert.Equal("/signin?error=failed", await Run(link: false, denied: false));
    }

    [Fact]
    public async Task Link_callback_for_the_wrong_account_goes_to_account_with_a_message()
    {
        using var f = NewFactory();
        await SignInFlowTests.EnableAsync(f, "Google", "Discord");
        var s = await UserSession.SignedInAsync(f, Id("g1"));

        await s.ExternalAsync(SignInFlowTests.Id("Discord", "d1"), link: s.UserId!.Value + 100);
        var res = await s.GetAsync("/signin/callback");

        Assert.Equal("/account?r=linkfailed", Loc(res));
        var html = await (await s.GetAsync("/account?r=linkfailed")).Content.ReadAsStringAsync();
        Assert.Contains("data-account-error=\"linkfailed\"", html);
    }
}
