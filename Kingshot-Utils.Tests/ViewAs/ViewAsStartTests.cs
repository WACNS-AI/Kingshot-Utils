using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>Starting a view: who may, what it needs, and what refuses it.</summary>
public class ViewAsStartTests
{
    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    [Fact]
    public async Task Start_needs_an_owner_and_the_password_again()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var plain = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain Pat"));

        // While there is no owner a signed-in visitor is sent to the claim form, never past it.
        Assert.Equal("/admin/claim", Loc(await plain.GetAsync($"/admin/users")));

        var owner = await OwnerAsync(f);

        // Anonymous: sent to sign in. A signed-in non-owner: 403. Neither starts anything.
        var anon = await new UserSession(f).PostAsync($"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal(HttpStatusCode.Redirect, anon.StatusCode);
        Assert.StartsWith("/signin", Loc(anon));
        var refused = await StartAsync(plain, target);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(plain.HasCookie(ViewAsTicket.CookieName));

        // Owner without the right password: back to the list with the error, no ticket, no session row.
        var wrong = await StartAsync(owner, target, password: WrongPassword());
        Assert.Equal("/admin/users?error=viewas-password", Loc(wrong));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
        Assert.Equal(0, await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM view_as_sessions"));

        // Empty password is no password.
        Assert.Equal("/admin/users?error=viewas-password", Loc(await StartAsync(owner, target, password: "")));

        // The right one starts it.
        await StartOkAsync(owner, target);
        Assert.Equal(1, await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM view_as_sessions WHERE ended_utc IS NULL"));
    }

    [Fact]
    public async Task Start_without_an_antiforgery_token_is_refused()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        var res = await owner.PostAsync($"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task The_password_is_throttled_like_the_admin_login()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        for (var i = 0; i < Kingshot_Utils.Admin.LoginThrottle.MaxFailures; i++)
            await StartAsync(owner, target, password: WrongPassword());

        // Locked now: even the right password is turned away.
        Assert.Equal("/admin/users?error=viewas-locked", Loc(await StartAsync(owner, target)));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task Full_access_is_refused_while_its_setting_is_off_and_allowed_when_on()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);

        var off = await StartAsync(owner, target, "full");
        Assert.Equal("/admin/users?error=viewas-full", Loc(off));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));

        // The mode is not even offered while the switch is off.
        var html = await PageAsync(owner, "/admin/users");
        Assert.DoesNotContain("value=\"full\"", html);

        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        Assert.Contains("value=\"full\"", await PageAsync(owner, "/admin/users"));
        await StartOkAsync(owner, target, "full");
        Assert.Contains("data-viewas=\"full\"", await PageAsync(owner, "/"));
    }

    [Fact]
    public async Task An_unknown_mode_is_refused()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        Assert.Equal("/admin/users?error=viewas-full", Loc(await StartAsync(owner, target, "god")));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task Another_owner_a_banned_user_and_a_missing_account_cannot_be_viewed()
    {
        using var f = NewFactory();
        var banned = await AddUserAsync(f, "banned", "Banned Bo");
        await f.Services.GetRequiredService<AccountService>().SetBannedAsync(banned, true);
        var owner = await OwnerAsync(f);
        var ownerId = owner.UserId!.Value;

        Assert.Equal("/admin/users?error=viewas-target", Loc(await StartAsync(owner, ownerId))); // an owner (here: themself)
        Assert.Equal("/admin/users?error=viewas-target", Loc(await StartAsync(owner, banned)));
        Assert.Equal("/admin/users?error=viewas-target", Loc(await StartAsync(owner, 999_999)));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));

        // The page does not offer the form for them either.
        var html = await PageAsync(owner, "/admin/users");
        Assert.DoesNotContain($"/admin/users/{ownerId}/view-as", html);
        Assert.DoesNotContain($"/admin/users/{banned}/view-as", html);
    }

    [Fact]
    public async Task A_non_owner_account_holding_the_admin_cookie_cannot_view_itself()
    {
        using var f = NewFactory();
        await OwnerAsync(f); // an owner exists, so the admin login is open to the password
        var other = await AddUserAsync(f, "other", "Other Ola");
        var plain = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain Pat"));
        var login = await plain.PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.True(plain.HasCookie(AdminAuth.CookieName));

        Assert.Equal("/admin/users?error=viewas-target", Loc(await StartAsync(plain, plain.UserId!.Value)));
        Assert.False(plain.HasCookie(ViewAsTicket.CookieName));

        // Someone else is fine.
        await StartOkAsync(plain, other);
    }

    [Fact]
    public async Task A_view_cannot_start_inside_a_view()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var other = await AddUserAsync(f, "other", "Other Ola");
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        // The admin area is shut while viewing, so there is no form to post and the post itself is refused.
        var nested = await owner.PostAsync($"/admin/users/{other}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });
        Assert.Equal(HttpStatusCode.Forbidden, nested.StatusCode);
        Assert.Equal(1, await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM view_as_sessions"));
    }

    [Fact]
    public async Task Starts_are_rate_limited_per_hour()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        await SaveSettingsAsync(f, s => s with { ViewAsMaxStartsPerHour = 2 });
        var owner = await OwnerAsync(f);

        for (var i = 0; i < 2; i++)
        {
            await StartOkAsync(owner, target);
            var stop = await owner.PostFormAsync("/", "/view-as/stop");
            Assert.Equal("/admin/users", Loc(stop));
        }

        Assert.Equal("/admin/users?error=viewas-rate", Loc(await StartAsync(owner, target)));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task Start_is_refused_while_the_feature_is_switched_off()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await SaveSettingsAsync(f, s => s with { ViewAsEnabled = false });

        Assert.Equal("/admin/users?error=viewas-off", Loc(await StartAsync(owner, target)));
        Assert.DoesNotContain("data-user-view-as", await PageAsync(owner, "/admin/users"));
    }

    [Fact]
    public async Task The_break_glass_owner_can_start_a_view_and_a_site_account_owner_gets_the_admin_cookie()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);

        // Password-only owner: no account, so the session has no owner id.
        var admin = await AdminSession.SignedInAsync(f);
        var res = await admin.PostFormAsync("/admin/users", $"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });
        Assert.Equal("/", Loc(res));
        Assert.Contains("data-viewas=\"readonly\"", await BodyAsync(await admin.GetAsync("/")));
        Assert.Equal(1, await f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM view_as_sessions WHERE owner_user_id IS NULL"));

        // An owner who signed in with their account only has no admin cookie until the password is entered here.
        using var g = NewFactory();
        var t2 = await AddUserAsync(g, "target", UserName);
        var owner = await OwnerAsync(g);
        Assert.False(owner.HasCookie(AdminAuth.CookieName));
        await StartOkAsync(owner, t2);
        Assert.True(owner.HasCookie(AdminAuth.CookieName));
    }
}
