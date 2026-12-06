using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>What the owner sees while viewing: the banner, the target's pages, and the doors that stay shut.</summary>
public class ViewAsPagesTests
{
    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    [Fact]
    public async Task The_banner_shows_on_every_page_with_the_name_mode_time_and_a_stop_button()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        Assert.False(HasBanner(await PageAsync(owner, "/"))); // not before

        await StartOkAsync(owner, target);
        foreach (var url in new[] { "/", "/account", "/privacy", "/advisor" })
        {
            var html = await PageAsync(owner, url);
            Assert.Contains("data-viewas=\"readonly\"", html);
            Assert.Contains($"data-viewas-user=\"{target}\"", html);
            Assert.Contains(UserName, html);
            Assert.Contains("data-viewas-ends", html);
            Assert.Contains("action=\"/view-as/stop\"", html);
            Assert.Contains("data-viewas-stop", html);
        }

        // 15 minutes by default, counted down from the start.
        Assert.Matches("ends in (14|15) min", await PageAsync(owner, "/"));
    }

    [Fact]
    public async Task Pages_render_as_the_target_and_not_as_the_owner()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);

        // Before: the owner's own account page and the admin link in the account menu.
        var before = await PageAsync(owner, "/account");
        Assert.Contains(OwnerName, before);
        Assert.Contains("data-admin-link", before);

        await StartOkAsync(owner, target);
        var account = await owner.GetAsync("/account");
        Assert.Equal(HttpStatusCode.OK, account.StatusCode);
        var html = await BodyAsync(account);
        Assert.Contains(UserName, html);
        Assert.DoesNotContain(OwnerName, html);
        Assert.DoesNotContain("data-admin-link", html); // the target is not an owner
        Assert.True(account.Headers.CacheControl?.NoStore == true);

        // A page that names a scheme ([Authorize(AuthenticationSchemes = "User")]) must not fall back to the owner's cookie.
        var advisor = await PageAsync(owner, "/advisor");
        Assert.DoesNotContain(OwnerName, advisor);
        Assert.Contains(UserName, advisor);
    }

    [Theory]
    [InlineData("readonly")]
    [InlineData("full")]
    public async Task The_admin_area_is_not_reachable_as_the_target_in_either_mode(string mode)
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f, adminCookie: true);
        await StartOkAsync(owner, target, mode);

        foreach (var url in new[] { "/admin", "/admin/users", "/admin/audit", "/admin/login", "/admin/claim", "/admin/settings", "/ADMIN/users/" })
        {
            var res = await owner.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            var html = await BodyAsync(res);
            Assert.Contains("data-viewas-blocked=\"forbidden\"", html);
            Assert.Contains("Not available while viewing as a user", html);
        }

        // Admin POSTs too: nothing is banned, nothing saved.
        var ban = await owner.PostAsync($"/admin/users/{target}/ban", new() { ["banned"] = "true" });
        Assert.Equal(HttpStatusCode.Forbidden, ban.StatusCode);
        var logout = await owner.PostAsync("/admin/logout", []);
        Assert.Equal(HttpStatusCode.Forbidden, logout.StatusCode);
        Assert.True(owner.HasCookie(AdminAuth.CookieName));
    }

    [Theory]
    [InlineData("readonly")]
    [InlineData("full")]
    public async Task Pages_that_are_never_available_are_blocked_in_both_modes(string mode)
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target, mode);

        foreach (var url in new[] { "/signin", "/signin/callback", "/account/claim", "/account/claim?id=123", "/privacy/delete-data", "/privacy/remove-player", "/plans" })
        {
            var res = await owner.GetAsync(url);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Contains("data-viewas-blocked=\"forbidden\"", await BodyAsync(res));
        }

        // The actions behind them too: linked logins, primary email, deletion, claims, data removal.
        foreach (var url in new[] { "/account/link/Google", "/account/unlink/Google", "/account/primary-email/Google", "/account/delete", "/account/claim", "/account/claim/1/withdraw", "/privacy/remove-player", "/signin/Google" })
        {
            var res = await owner.PostFormAsync("/", url, []);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            Assert.Contains("data-viewas-blocked=\"forbidden\"", await BodyAsync(res));
        }

        // The owner-only actions outside /admin are guarded by endpoint metadata, not by path.
        var watch = await owner.PostFormAsync("/", "/watchlist/add", new() { ["governorId"] = "12345678" });
        Assert.Equal(HttpStatusCode.Forbidden, watch.StatusCode);

        // And the target's account is still there.
        Assert.NotNull(await f.Services.GetRequiredService<Kingshot_Utils.Features.Accounts.AccountService>().GetAsync(target));
    }

    [Fact]
    public async Task Stop_returns_the_owners_own_view_and_the_old_cookie_does_nothing()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        var ticket = owner.CookieValue(ViewAsTicket.CookieName)!;

        // Stop needs its antiforgery token like any POST.
        var forged = await owner.PostAsync("/view-as/stop", []);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.True(HasBanner(await PageAsync(owner, "/")));

        var stop = await owner.PostFormAsync("/", "/view-as/stop");
        Assert.Equal("/admin/users", Loc(stop));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));

        var home = await PageAsync(owner, "/account");
        Assert.False(HasBanner(home));
        Assert.Contains(OwnerName, home);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/admin/users")).StatusCode);

        // Replay: the same cookie, planted again, is ignored and thrown away.
        owner.SetCookie(ViewAsTicket.CookieName, ticket);
        var replay = await PageAsync(owner, "/account");
        Assert.False(HasBanner(replay));
        Assert.Contains(OwnerName, replay);
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
        Assert.Equal("stopped", (await SessionAsync(f)).Reason);
    }

    [Fact]
    public async Task Stop_without_a_view_just_goes_home()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        Assert.Equal("/", Loc(await owner.PostFormAsync("/account", "/view-as/stop")));
    }

    [Fact]
    public async Task The_password_only_owner_sees_the_targets_account_page_too()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var admin = await AdminSession.SignedInAsync(f); // no site cookie at all
        await admin.PostFormAsync("/admin/users", $"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });

        var res = await admin.GetAsync("/account");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(UserName, await res.Content.ReadAsStringAsync());
    }
}
