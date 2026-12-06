using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>How a view ends, and that a ticket is worth nothing once it has.</summary>
public class ViewAsLifecycleTests
{
    [Fact]
    public async Task An_expired_view_falls_back_to_the_owners_own_view_with_a_one_time_notice()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        Assert.True(HasBanner(await PageAsync(owner, "/account")));

        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("UPDATE view_as_sessions SET expires_utc = @past", new { past = DateTime.UtcNow.AddMinutes(-1) });

        var first = await PageAsync(owner, "/account");
        Assert.False(HasBanner(first));
        Assert.Contains(OwnerName, first);
        Assert.Contains("data-viewas-ended=\"expired\"", first);
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));

        // One time only.
        Assert.DoesNotContain("data-viewas-ended", await PageAsync(owner, "/account"));
        Assert.Equal("expired", (await SessionAsync(f)).Reason);
    }

    [Fact]
    public async Task An_expiry_met_on_a_post_leaves_its_notice_for_the_next_page()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var page = await PageAsync(owner, "/account"); // a token minted as the target
        var token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("UPDATE view_as_sessions SET expires_utc = @past", new { past = DateTime.UtcNow.AddMinutes(-1) });

        await owner.PostAsync("/view-as/stop", new() { ["__RequestVerificationToken"] = token });
        Assert.Contains("data-viewas-ended=\"expired\"", await PageAsync(owner, "/"));
        Assert.DoesNotContain("data-viewas-ended", await PageAsync(owner, "/"));
    }

    [Fact]
    public async Task Stop_pressed_after_the_view_already_ended_goes_home_rather_than_failing_its_token()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var page = await PageAsync(owner, "/account"); // the banner's Stop token, minted as the target
        var token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("UPDATE view_as_sessions SET expires_utc = @past", new { past = DateTime.UtcNow.AddMinutes(-1) });

        var stop = await owner.PostAsync("/view-as/stop", new() { ["__RequestVerificationToken"] = token });
        Assert.Equal(HttpStatusCode.Redirect, stop.StatusCode);
        Assert.Equal("/", stop.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Stop_while_viewing_still_needs_its_antiforgery_token()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        var stop = await owner.PostAsync("/view-as/stop", []);
        Assert.Equal(HttpStatusCode.BadRequest, stop.StatusCode);
        Assert.False((await SessionAsync(f)).Ended);
    }

    [Fact]
    public async Task The_ticket_cookie_outlives_the_ticket_so_the_server_sees_the_expiry()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        var res = await StartAsync(owner, target);
        var setCookie = res.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(ViewAsTicket.CookieName + "=", StringComparison.Ordinal));
        var expires = DateTimeOffset.Parse(
            System.Text.RegularExpressions.Regex.Match(setCookie, "expires=([^;]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture
        );
        var ticketEnds = await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<DateTime>("SELECT expires_utc FROM view_as_sessions");
        Assert.True(expires.UtcDateTime >= DateTime.SpecifyKind(ticketEnds, DateTimeKind.Utc).AddHours(12), setCookie);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_ordinary_users_or_an_anonymous_sign_out_leaves_the_owners_views_open()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);

        // A password-only owner (no account: the session row has no owner id) and an account owner, each viewing.
        var admin = await AdminSession.SignedInAsync(f);
        var started = await admin.PostFormAsync("/admin/users", $"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });
        Assert.Equal(HttpStatusCode.Redirect, started.StatusCode);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        var plain = await UserSession.SignedInAsync(f, Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "plain", name: "Plain Pat"));
        Assert.Equal(HttpStatusCode.Redirect, (await plain.PostFormAsync("/account", "/signout")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await new UserSession(f).PostFormAsync("/", "/signout")).StatusCode);

        var db = f.Services.GetRequiredService<IMySqlDb>();
        Assert.Equal(2, await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM view_as_sessions WHERE ended_utc IS NULL"));
        Assert.True(HasBanner(await BodyAsync(await admin.GetAsync("/"))));
        Assert.True(HasBanner(await PageAsync(owner, "/")));
    }

    [Fact]
    public async Task The_ticket_is_ignored_and_ended_when_the_admin_cookie_is_gone()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        // The admin cookie is gone (admin sign-out in another tab, or it expired): the ticket alone is not enough.
        var browser = Browser(f, owner, UserSession.UserCookie, ViewAsTicket.CookieName);
        var html = await PageAsync(browser, "/account");
        Assert.False(HasBanner(html));
        Assert.Contains(OwnerName, html);
        Assert.Equal("owner-signed-out", (await SessionAsync(f)).Reason);
        Assert.False(browser.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task The_ticket_is_ignored_when_the_owners_site_cookie_is_gone_or_another_account()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var ticket = owner.CookieValue(ViewAsTicket.CookieName)!;
        var adminCookie = owner.CookieValue(AdminAuth.CookieName)!;

        // Somebody with only the admin cookie and the ticket (the owner's site cookie missing) is not the owner the ticket names.
        var other = new UserSession(f);
        other.SetCookie(AdminAuth.CookieName, adminCookie);
        other.SetCookie(ViewAsTicket.CookieName, ticket);
        Assert.False(HasBanner(await PageAsync(other, "/")));
        Assert.Equal("owner-signed-out", (await SessionAsync(f)).Reason);
    }

    [Fact]
    public async Task Admin_sign_out_ends_open_sessions_even_when_their_cookie_is_elsewhere()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f, adminCookie: true);
        await StartOkAsync(owner, target);
        var viewing = Browser(f, owner, UserSession.UserCookie, AdminAuth.CookieName, ViewAsTicket.CookieName);
        var signingOut = Browser(f, owner, UserSession.UserCookie, AdminAuth.CookieName); // another tab, not viewing

        Assert.Equal(HttpStatusCode.Redirect, (await signingOut.PostFormAsync("/admin/users", "/admin/logout", [])).StatusCode);
        Assert.Equal("owner-signed-out", (await SessionAsync(f)).Reason);

        // Signing back in (the old admin cookie is still valid to the server in this test) does not bring the view back.
        Assert.False(HasBanner(await PageAsync(viewing, "/")));
    }

    [Fact]
    public async Task A_real_sign_out_by_the_owner_ends_the_session_too()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var viewing = Browser(f, owner, UserSession.UserCookie, AdminAuth.CookieName, ViewAsTicket.CookieName);
        var signingOut = Browser(f, owner, UserSession.UserCookie, AdminAuth.CookieName); // a tab that is not viewing

        Assert.Equal(HttpStatusCode.Redirect, (await signingOut.PostFormAsync("/account", "/signout")).StatusCode);
        Assert.Equal("owner-signed-out", (await SessionAsync(f)).Reason);
        Assert.False(signingOut.HasCookie(UserSession.UserCookie));
        Assert.False(HasBanner(await PageAsync(viewing, "/")));
    }

    [Fact]
    public async Task The_view_ends_when_the_target_is_banned()
    {
        using var f = NewFactory();
        var accounts = f.Services.GetRequiredService<AccountService>();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        Assert.True(HasBanner(await PageAsync(owner, "/")));

        await accounts.SetBannedAsync(target, true);
        var html = await PageAsync(owner, "/");
        Assert.False(HasBanner(html));
        Assert.Contains("data-viewas-ended=\"target-ineligible\"", html);
        Assert.Equal("target-ineligible", (await SessionAsync(f)).Reason);
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task The_view_ends_when_the_target_is_deleted()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        await f.Services.GetRequiredService<AccountService>().DeleteAsync(target); // the session row goes with the account
        var html = await PageAsync(owner, "/account");
        Assert.False(HasBanner(html));
        Assert.Contains(OwnerName, html);
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task The_view_ends_when_the_feature_is_switched_off()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        await SaveSettingsAsync(f, s => s with { ViewAsEnabled = false });

        var html = await PageAsync(owner, "/");
        Assert.False(HasBanner(html));
        Assert.Contains("data-viewas-ended=\"disabled\"", html);
    }

    [Fact]
    public async Task A_forged_tampered_or_swapped_ticket_does_nothing()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var other = await AddUserAsync(f, "other", "Other Ola");
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var ticket = owner.CookieValue(ViewAsTicket.CookieName)!;

        UserSession With(string value)
        {
            var b = Browser(f, owner, UserSession.UserCookie, AdminAuth.CookieName);
            b.SetCookie(ViewAsTicket.CookieName, value);
            return b;
        }

        foreach (var bad in new[] { "garbage", "", ticket[..^3] + "AAA", ticket + "x", new string('A', 3000) })
        {
            var browser = With(bad);
            var html = await PageAsync(browser, "/account");
            Assert.False(HasBanner(html));
            Assert.Contains(OwnerName, html);
            if (bad.Length > 0) // an empty cookie is no cookie: the server never sees it, so there is nothing to delete
                Assert.False(browser.HasCookie(ViewAsTicket.CookieName));
        }

        // The genuine session was never touched by the junk: its ticket still works.
        Assert.True(HasBanner(await PageAsync(With(ticket), "/")));

        // A sealed ticket for a session row that does not exist is no ticket.
        var codec = f.Services.GetRequiredService<ViewAsTicketCodec>();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var invented = codec.Protect(new ViewAsTicket(ViewAsStore.NewId(), owner.UserId, other, "full", now, now + 900));
        Assert.False(HasBanner(await PageAsync(With(invented), "/")));

        // Nor is a real session's id with another target or a stronger mode written into the ticket.
        var real = codec.Unprotect(ticket)!;
        Assert.False(HasBanner(await PageAsync(With(codec.Protect(real with { Target = other })), "/")));
        Assert.False(HasBanner(await PageAsync(With(codec.Protect(real with { Mode = "full" })), "/")));
        Assert.False(HasBanner(await PageAsync(With(codec.Protect(real with { Owner = null })), "/")));
    }

    [Fact]
    public async Task The_ticket_cookie_is_http_only_strict_and_expires_with_the_session()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        var res = await StartAsync(owner, target);
        var line = res.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(ViewAsTicket.CookieName + "=", StringComparison.Ordinal));
        Assert.Contains("httponly", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=", line, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("owner-pass", line);
    }
}
