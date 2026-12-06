using System.Net;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>Read-only refuses every unsafe request except Stop and sign-out; full access lets the rest through, as the user.</summary>
public class ViewAsReadOnlyTests
{
    private const string Gid = "12345678";

    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    [Fact]
    public async Task Read_only_refuses_a_post_and_changes_nothing_but_still_allows_stop()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var links = f.Services.GetRequiredService<GovernorLinkStore>();
        await links.LinkAsync(target, Gid);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        // Unlinking the player, claiming gift codes and a theme change are all unsafe requests: refused with the explanation.
        foreach (var (form, url, fields) in new (string, string, Dictionary<string, string>)[]
        {
            ("/account", "/account/player", new() { ["clear"] = "true" }),
            ("/account", "/account/home", new() { ["clear"] = "true" }),
            ("/", "/home/claim", []),
            ("/account", "/theme", new() { ["theme"] = "night", ["returnUrl"] = "/account" }),
        })
        {
            var res = await owner.PostFormAsync(form, url, fields);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            var html = await BodyAsync(res);
            Assert.Contains("data-viewas-blocked=\"readonly\"", html);
            Assert.Contains("Read-only view: actions are off", html);
            Assert.True(HasBanner(html)); // the bar is on the explanation too, with Stop
        }

        Assert.Equal(Gid, (await links.GetAsync(target))!.GovernorId);

        // GET still works; the language switch (a browser cookie) works; Stop works.
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/account")).StatusCode);
        var lang = await owner.PostFormAsync("/account", "/language/set", new() { ["culture"] = "ar", ["returnUrl"] = "/account" });
        Assert.NotEqual(HttpStatusCode.Forbidden, lang.StatusCode);
        var stop = await owner.PostFormAsync("/account", "/view-as/stop");
        Assert.Equal("/admin/users", Loc(stop));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
    }

    [Fact]
    public async Task Full_access_lets_the_same_request_through_as_the_user()
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        var target = await AddUserAsync(f, "target", UserName);
        var links = f.Services.GetRequiredService<GovernorLinkStore>();
        await links.LinkAsync(target, Gid);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target, "full");

        var res = await owner.PostFormAsync("/account", "/account/player", new() { ["clear"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/account?r=playercleared", Loc(res));

        // It happened to the target's account, not the owner's.
        Assert.Null(await links.GetAsync(target));
        Assert.Null(await links.GetAsync(owner.UserId!.Value));
    }

    [Fact]
    public async Task Full_access_ends_at_its_next_request_when_the_switch_is_turned_off()
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target, "full");
        Assert.True(HasBanner(await PageAsync(owner, "/")));

        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = false });
        var html = await PageAsync(owner, "/");
        Assert.False(HasBanner(html));
        Assert.Contains("data-viewas-ended=\"full-access-off\"", html);
        Assert.Equal("full-access-off", (await SessionAsync(f)).Reason);
    }

    [Fact]
    public async Task Sign_out_while_viewing_ends_the_view_and_leaves_the_owner_signed_in()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);

        var res = await owner.PostFormAsync("/account", "/signout");
        Assert.Equal("/admin/users", Loc(res));
        Assert.False(owner.HasCookie(ViewAsTicket.CookieName));
        Assert.True(owner.HasCookie(UserSession.UserCookie));
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/admin/users")).StatusCode);
        Assert.Equal("stopped", (await SessionAsync(f)).Reason);
    }
}
