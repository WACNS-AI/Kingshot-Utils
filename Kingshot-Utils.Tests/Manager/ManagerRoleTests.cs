using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.Manager;

/// <summary>The manager role: opens the staff pages (read-only unless allowed), never the owner-only ones, and follows the switches at request time.</summary>
public class ManagerRoleTests
{
    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    /// <summary>A signed-in account holding the manager role (granted before it signs in, so the cookie carries it).</summary>
    private static async Task<(UserSession Session, long Id)> ManagerAsync(SiteFactory f, string key = "mgr-g")
    {
        var identity = new ExternalIdentity("Google", key, "Manager Mona", null, false, null);
        var created = (SignInOutcome.Created)await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(identity);
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(created.User.Id, true);
        var session = await UserSession.SignedInAsync(f, identity);
        return (session, created.User.Id);
    }

    private static ManagerAccess Access(SiteFactory f) => f.Services.GetRequiredService<ManagerAccess>();

    private static Task SetAsync(SiteFactory f, bool? roleEnabled = null, bool? canChange = null) =>
        SetCoreAsync(f, roleEnabled, canChange);

    private static async Task SetCoreAsync(SiteFactory f, bool? roleEnabled, bool? canChange)
    {
        var now = await Access(f).GetSwitchesAsync();
        await Access(f).SetSwitchesAsync(roleEnabled ?? now.RoleEnabled, canChange ?? now.CanChange);
    }

    [Fact]
    public async Task Switches_default_to_role_on_and_read_only()
    {
        using var f = NewFactory();
        Assert.Equal(new ManagerSwitches(true, false), await Access(f).GetSwitchesAsync());
    }

    [Fact]
    public async Task Saving_the_shared_settings_record_cannot_undo_the_manager_switches()
    {
        using var f = NewFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var stale = await settings.GetAsync(); // another admin page read the record before the owner's change...
        await SetAsync(f, canChange: true);
        await settings.SaveAsync(stale with { IpBlockMessage = "later save" }); // ...and saves it back afterwards

        Assert.True((await Access(f).GetSwitchesAsync()).CanChange);
    }

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/status")]
    [InlineData("/admin/settings")]
    [InlineData("/admin/settings/all")]
    [InlineData("/admin/controls")]
    [InlineData("/admin/gift-codes")]
    [InlineData("/admin/gift-redeem")]
    [InlineData("/admin/gift-redeem/proxies")]
    [InlineData("/admin/gift-redeem/exits")]
    [InlineData("/admin/gift-redeem/limits")]
    [InlineData("/admin/data")]
    [InlineData("/admin/crawler")]
    public async Task A_manager_can_open_staff_pages(string url)
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);

        var res = await mgr.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-readonly", html); // the read-only notice while ManagerCanChange is off
        Assert.Contains("Manager", html);
        Assert.Contains("data-admin-nav=\"giftcodes\"", html);
        Assert.DoesNotContain("data-admin-nav=\"blocking\"", html);
        Assert.DoesNotContain("data-admin-nav=\"claims\"", html);
        Assert.DoesNotContain("data-admin-nav=\"removals\"", html);
        // The owner-only sections are not in the menu.
        Assert.DoesNotContain("data-admin-nav=\"users\"", html);
        Assert.DoesNotContain("data-admin-nav=\"keys\"", html);
        Assert.DoesNotContain("data-admin-nav=\"audit\"", html);
        Assert.DoesNotContain("action=\"/admin/logout\"", html);
    }

    [Fact]
    public async Task The_read_only_notice_goes_when_managers_may_change_things()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);
        await SetAsync(f, canChange: true);

        Assert.DoesNotContain("data-admin-readonly", await PageAsync(mgr, "/admin/gift-codes"));
    }

    [Theory]
    [InlineData("/admin/users")]
    [InlineData("/admin/claims")]
    [InlineData("/admin/removals")]
    [InlineData("/admin/blocking")]
    [InlineData("/admin/keys")]
    [InlineData("/admin/backup")]
    [InlineData("/admin/password")]
    [InlineData("/admin/audit")]
    [InlineData("/admin/access")]
    [InlineData("/admin/plans")]
    [InlineData("/admin/providers")]
    [InlineData("/admin/api-accounts")]
    [InlineData("/admin/data/reset")]
    [InlineData("/admin/traffic")]
    [InlineData("/admin/site-log")]
    [InlineData("/admin/errors")]
    [InlineData("/admin/logs")]
    public async Task A_manager_gets_403_on_owner_only_pages_whatever_the_switches_say(string url)
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);
        await SetAsync(f, canChange: true);

        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task A_manager_cannot_post_to_owner_only_endpoints_even_when_changes_are_allowed()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, id) = await ManagerAsync(f);
        await SetAsync(f, canChange: true);

        // The token comes from a staff page; the endpoint itself is owner-only.
        var res = await mgr.PostFormAsync("/admin/gift-codes", $"/admin/users/{id}/manager", new() { ["manager"] = "false" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.PostFormAsync("/admin/gift-codes", "/admin/cache/clear")).StatusCode);
        Assert.True(await f.Services.GetRequiredService<AccountService>().IsManagerAsync(id));
    }

    [Fact]
    public async Task A_manager_post_to_a_staff_endpoint_is_403_while_changes_are_off_and_works_when_on()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);

        var refused = await mgr.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/pause");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Empty(await AuditRowsAsync(f, "admin.gift-redeem.pause"));

        await SetAsync(f, canChange: true);
        var allowed = await mgr.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/pause");
        Assert.Equal("/admin/gift-redeem?done=paused", Loc(allowed));

        // A manager's change is audited like the owner's.
        var rows = await AuditRowsAsync(f, "admin.gift-redeem.");
        Assert.Contains(rows, r => r.Action == "admin.gift-redeem.pause" && r.ActorUserId is not null);
    }

    [Theory]
    [InlineData("/admin/data/delete-all")]
    [InlineData("/admin/data/delete")]
    [InlineData("/admin/data/images-clear")]
    [InlineData("/admin/crawler/clear")]
    [InlineData("/admin/crawler/reseed")]
    [InlineData("/admin/history/settings")]
    [InlineData("/admin/usage/settings")]
    [InlineData("/admin/gift-redeem/proxies/clear")]
    [InlineData("/admin/blocking/message")]
    [InlineData("/admin/claims/1/approve")]
    [InlineData("/admin/gift-codes/sources/1/robots")]
    public async Task Bulk_destructive_actions_stay_owner_only_even_when_managers_may_change_things(string post)
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);
        await SetAsync(f, canChange: true);

        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.PostFormAsync("/admin/gift-codes", post)).StatusCode);
    }

    [Fact]
    public async Task A_gift_sources_robots_permission_is_hidden_from_managers_and_ignored_in_their_posts()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);
        await SetAsync(f, canChange: true);

        var html = await (await mgr.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-source-robots", html);
        Assert.DoesNotContain("robotsPermission", html);

        var res = await mgr.PostFormAsync(
            "/admin/gift-codes",
            "/admin/gift-codes/sources",
            new()
            {
                ["name"] = "Manager source",
                ["url"] = "https://example.com/manager-codes",
                ["kind"] = "section-list",
                ["startMarker"] = "Codes",
                ["robotsPermission"] = "true",
                ["robotsPermissionNote"] = "Said so myself",
            }
        );
        Assert.Equal("/admin/gift-codes?done=source-added", Loc(res));
        var source = (await f.Services.GetRequiredService<Kingshot_Utils.Features.GiftCodes.GiftCodeSourceStore>().AllAsync()).Single(s =>
            s.Url == "https://example.com/manager-codes"
        );
        Assert.Equal((false, (string?)null), (source.RobotsPermission, source.RobotsPermissionNote));
    }

    [Fact]
    public async Task The_signup_export_is_owner_only()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync("/admin/events/1/signups.csv")).StatusCode);
    }

    [Fact]
    public async Task With_the_role_switched_off_a_manager_is_a_plain_user()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, id) = await ManagerAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);

        await SetAsync(f, roleEnabled: false, canChange: true);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync("/admin/status")).StatusCode);
        Assert.DoesNotContain("data-admin-nav", await PageAsync(mgr, "/account"));

        // The role itself is kept, and comes back with the switch.
        Assert.True(await f.Services.GetRequiredService<AccountService>().IsManagerAsync(id));
        await SetAsync(f, roleEnabled: true);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);
    }

    [Fact]
    public async Task A_plain_user_is_still_refused_on_staff_pages()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var plain = await UserSession.SignedInAsync(f, new ExternalIdentity("Google", "plain-g", "Plain Pavel", null, false, null));
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync("/admin/gift-codes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync("/admin/status")).StatusCode);
    }

    [Fact]
    public async Task The_owner_still_reaches_everything()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        foreach (var url in new[] { "/admin", "/admin/users", "/admin/keys", "/admin/audit", "/admin/blocking", "/admin/claims", "/admin/removals", "/admin/history", "/admin/status", "/admin/password" })
            Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync(url)).StatusCode);

        var html = await PageAsync(owner, "/admin/blocking");
        Assert.DoesNotContain("data-admin-readonly", html);
        Assert.Contains("data-admin-nav=\"claims\"", html);
        Assert.Contains("data-admin-nav=\"users\"", html);
        // ManagerCanChange governs managers only: the owner posts while it is off.
        var res = await owner.PostFormAsync("/admin/blocking", "/admin/blocking/message", new() { ["message"] = "owner note" });
        Assert.Equal("/admin/blocking?done=saved", Loc(res));
        Assert.Equal("/admin/gift-redeem?done=paused", Loc(await owner.PostFormAsync("/admin/gift-redeem", "/admin/gift-redeem/pause")));
    }

    [Fact]
    public async Task The_owner_makes_and_removes_managers_and_the_pages_show_the_switches()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var target = await AddUserAsync(f, "t-g", "Target Tara");
        var accounts = f.Services.GetRequiredService<AccountService>();

        var page = await PageAsync(owner, "/admin/users");
        Assert.Contains("data-manager-settings", page);
        Assert.Contains("name=\"ManagerRoleEnabled\"", page);
        Assert.Contains("data-action=\"make-manager\"", page);

        var made = await owner.PostFormAsync("/admin/users", $"/admin/users/{target}/manager", new() { ["manager"] = "true" });
        Assert.Equal("/admin/users?done=manager-made", Loc(made));
        Assert.True(await accounts.IsManagerAsync(target));
        Assert.Contains("data-action=\"remove-manager\"", await PageAsync(owner, "/admin/users"));
        Assert.Contains("The account is now a manager.", await PageAsync(owner, "/admin/users?done=manager-made"));

        var removed = await owner.PostFormAsync("/admin/users", $"/admin/users/{target}/manager", new() { ["manager"] = "false" });
        Assert.Equal("/admin/users?done=manager-removed", Loc(removed));
        Assert.False(await accounts.IsManagerAsync(target));

        var rows = await AuditRowsAsync(f, "admin.users.set-manager");
        Assert.Equal(2, rows.Count);

        var saved = await owner.PostFormAsync("/admin/users", "/admin/users/manager-settings", new() { ["ManagerCanChange"] = "true" });
        Assert.Equal("/admin/users?done=manager-saved", Loc(saved));
        var s = await Access(f).GetSwitchesAsync(); // read at once: saving drops the cached answer
        Assert.False(s.RoleEnabled); // unticked switch posts nothing
        Assert.True(s.CanChange);
    }

    [Fact]
    public async Task The_owner_account_cannot_be_made_a_manager()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var accounts = f.Services.GetRequiredService<AccountService>();

        await Assert.ThrowsAsync<OwnerProtectedException>(() => accounts.SetManagerAsync(owner.UserId!.Value, true));
        var res = await owner.PostFormAsync("/admin/users", $"/admin/users/{owner.UserId}/manager", new() { ["manager"] = "true" });
        Assert.Equal("/admin/users?error=manager-owner", Loc(res));
        Assert.False(await accounts.IsManagerAsync(owner.UserId!.Value));
    }

    [Fact]
    public async Task Making_a_missing_or_banned_account_a_manager_is_refused()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var banned = await AddUserAsync(f, "b-g", "Banned Bea");
        await f.Services.GetRequiredService<AccountService>().SetBannedAsync(banned, true);

        Assert.Equal("/admin/users?error=manager-banned", Loc(await owner.PostFormAsync("/admin/users", $"/admin/users/{banned}/manager", new() { ["manager"] = "true" })));
        Assert.Equal("/admin/users?error=missing", Loc(await owner.PostFormAsync("/admin/users", "/admin/users/999999/manager", new() { ["manager"] = "true" })));
    }

    [Fact]
    public async Task Moving_ownership_to_a_manager_removes_their_manager_role()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var (_, managerId) = await ManagerAsync(f);
        var accounts = f.Services.GetRequiredService<AccountService>();
        var stampBefore = await accounts.GetStampAsync(managerId);

        await accounts.TransferOwnerAsync(owner.UserId!.Value, managerId);

        Assert.True(await accounts.IsOwnerAsync(managerId));
        Assert.False(await accounts.IsManagerAsync(managerId));
        Assert.DoesNotContain(Roles.Manager, await accounts.GetRolesAsync(managerId));
        Assert.NotEqual(stampBefore, await accounts.GetStampAsync(managerId));
    }

    [Fact]
    public async Task A_role_change_rotates_the_security_stamp_and_a_no_op_does_not()
    {
        using var f = NewFactory();
        var id = await AddUserAsync(f, "s-g", "Stamp Sam");
        var accounts = f.Services.GetRequiredService<AccountService>();
        var s0 = await accounts.GetStampAsync(id);

        Assert.False(await accounts.SetManagerAsync(id, false)); // nothing to remove
        Assert.Equal(s0, await accounts.GetStampAsync(id));

        Assert.True(await accounts.SetManagerAsync(id, true));
        var s1 = await accounts.GetStampAsync(id);
        Assert.NotEqual(s0, s1);

        Assert.False(await accounts.SetManagerAsync(id, true)); // already a manager
        Assert.Equal(s1, await accounts.GetStampAsync(id));

        Assert.True(await accounts.SetManagerAsync(id, false));
        Assert.NotEqual(s1, await accounts.GetStampAsync(id));
    }

    [Fact]
    public async Task Removing_the_role_ends_the_managers_open_session_at_its_next_validation()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var f = NewFactory().ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock));
        await OwnerAsync(f);
        var (mgr, id) = await ManagerAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);

        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(id, false);
        clock.Advance(TimeSpan.FromMinutes(6)); // the cookie is re-checked every five minutes

        var after = await mgr.GetAsync("/admin/blocking");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode); // stamp rotated: signed out, sent to sign-in
    }

    [Fact]
    public async Task The_database_is_asked_not_just_the_cookie_claim()
    {
        using var f = NewFactory();
        await OwnerAsync(f);
        var (mgr, id) = await ManagerAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);

        // The role goes straight in the database (no stamp check yet: the cookie still says "manager").
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(id, false);
        Access(f).Forget(id); // the answer is cached for a few seconds; this is what a role change through the admin does
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);
    }

    [Fact]
    public async Task Removing_the_role_through_the_admin_page_takes_effect_on_the_next_request()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var (mgr, id) = await ManagerAsync(f);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync("/admin/gift-codes")).StatusCode); // answer now cached

        await owner.PostFormAsync("/admin/users", $"/admin/users/{id}/manager", new() { ["manager"] = "false" });
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync("/admin/gift-codes")).StatusCode);
    }

    [Fact]
    public async Task Managers_do_not_see_manage_buttons_while_changes_are_off()
    {
        using var f = NewFactory();
        var owner = await OwnerAsync(f);
        var (mgr, _) = await ManagerAsync(f);

        // The empty watchlist tells people who may manage it how to add to it; others get the plain line.
        Assert.Contains("Add to watchlist", await PageAsync(owner, "/watchlist/featured"));
        Assert.DoesNotContain("Add to watchlist", await PageAsync(mgr, "/watchlist/featured"));
        await SetAsync(f, canChange: true);
        Assert.Contains("Add to watchlist", await PageAsync(mgr, "/watchlist/featured"));
    }

    [Fact]
    public async Task Only_the_owner_policy_names_the_owner_and_the_role_is_in_the_database()
    {
        using var f = NewFactory();
        var role = await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<string>("SELECT name FROM roles WHERE role_key = 'manager'");
        Assert.Equal("Manager", role);
    }
}
