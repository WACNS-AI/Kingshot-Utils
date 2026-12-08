using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The Needs you card on /admin with the real sources and a real database: seeded rows, snooze, the header badge, manager and owner views.</summary>
public class NeedsYouPageTests
{
    private static async Task SeedAsync(SiteFactory f)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("INSERT INTO users (display_name, security_stamp, created_utc) VALUES ('Claimant', REPEAT('a', 32), UTC_TIMESTAMP(6))");
        await db.ExecuteAsync(
            "INSERT INTO governor_claims (governor_id, claimant_user_id, code, screenshot_type, status, created_utc) "
                + "VALUES ('100', (SELECT MIN(id) FROM users), 'ABC123', 'image/png', 'open', UTC_TIMESTAMP(6) - INTERVAL 4 DAY)"
        );
        for (var i = 0; i < 2; i++)
            await db.ExecuteAsync(
                "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES (@code, 'pending', UTC_TIMESTAMP(6), 'owner')",
                new { code = $"PEND{i}" }
            );
        await db.ExecuteAsync(
            "INSERT INTO player_removal_requests (governor_id, reason, status, created_utc) VALUES ('555', 'asked', 'pending', UTC_TIMESTAMP(6) - INTERVAL 9 DAY)"
        );
    }

    private static async Task<UserSession> ManagerAsync(SiteFactory f)
    {
        var identity = new ExternalIdentity("Google", "mgr-queue", "Manager Mona", null, false, null);
        var created = (SignInOutcome.Created)await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(identity);
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(created.User.Id, true);
        await f.Services.GetRequiredService<ManagerAccess>().SetSwitchesAsync(true, true);
        return await UserSession.SignedInAsync(f, identity);
    }

    private static async Task<string> OverviewAsync(AdminSession owner) => await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

    [Fact]
    public async Task The_real_sources_list_claims_privacy_and_codes_with_the_right_severity()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);

        var result = await f.Services.GetRequiredService<INeedsYouService>().GetAsync();

        var claims = result.Items.Single(i => i.Key == "claims.open");
        Assert.Equal((QueueSeverity.Bad, 1, "/admin/claims"), (claims.Severity, claims.Count, claims.Href)); // 4 days > 72 hours
        var removals = result.Items.Single(i => i.Key == "removals.pending");
        Assert.Equal(QueueSeverity.Bad, removals.Severity); // 9 days > 7
        Assert.Equal(["1", "7"], removals.Args);
        var codes = result.Items.Single(i => i.Key == "codes.pending");
        Assert.Equal((QueueSeverity.Warn, 2), (codes.Severity, codes.Count));
        Assert.Equal(["removals.pending", "claims.open", "codes.pending"], result.Items.Select(i => i.Key)); // Bad (oldest first), then Warn
    }

    [Fact]
    public async Task Failing_gift_sources_api_calls_and_redeems_raise_items_and_nothing_is_paused()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var enabledBefore = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_code_sources WHERE enabled = 1");
        await db.ExecuteAsync("UPDATE gift_code_sources SET state = 'failed', last_ok_utc = UTC_TIMESTAMP(6) - INTERVAL 30 HOUR WHERE id = (SELECT m FROM (SELECT MIN(id) AS m FROM gift_code_sources) x)");
        for (var i = 0; i < 12; i++)
        {
            await db.ExecuteAsync(
                "INSERT INTO api_calls (utc, source, kind, resource_key, status, error, key_id) VALUES (UTC_TIMESTAMP(6), 'Now', 'player', @k, 'Unavailable', NULL, 1)",
                new { k = "p" + i }
            );
            await db.ExecuteAsync(
                "INSERT INTO gift_code_redemptions (code_id, governor_id, status, next_attempt_utc, updated_utc) VALUES (1, @g, 'failed', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))",
                new { g = "9" + i }
            );
        }

        var items = (await f.Services.GetRequiredService<INeedsYouService>().GetAsync()).Items.ToDictionary(i => i.Key);

        var gift = items.Values.Single(i => i.Key.StartsWith("sources.gift.", StringComparison.Ordinal));
        Assert.Equal(QueueSeverity.Warn, gift.Severity); // the other sources are not failing
        Assert.Equal("Queue.Sources.Gift.Failing", gift.TitleKey);
        Assert.Equal(QueueSeverity.Bad, items["sources.api"].Severity); // every call failed
        Assert.Equal(["100", "12", "60"], items["sources.api"].Args);
        Assert.Equal((QueueSeverity.Bad, 12), (items["redeem.failed"].Severity, items["redeem.failed"].Count));
        // The queue only reports: the redeemer and the sources keep their own state.
        var enabled = await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_code_sources WHERE enabled = 1");
        Assert.Equal(enabledBefore, enabled);
    }

    [Fact]
    public async Task The_card_shows_the_items_and_the_old_claims_and_codes_tiles_are_gone()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await OverviewAsync(owner);

        Assert.Contains("data-needs-you", html);
        Assert.Contains("data-queue-item=\"claims.open\"", html);
        Assert.Contains("data-queue-item=\"codes.pending\"", html);
        Assert.Contains("data-queue-item=\"removals.pending\"", html);
        Assert.DoesNotContain("data-overview-item=\"claims\"", html);
        Assert.DoesNotContain("data-overview-item=\"codes\"", html);
        Assert.Contains("data-admin-queue-badge=\"3\"", html); // all three are Warn or Bad
    }

    [Fact]
    public async Task With_nothing_waiting_the_card_says_so_and_there_is_no_badge()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var html = await OverviewAsync(owner);

        Assert.Contains("data-queue-empty", html);
        Assert.DoesNotContain("data-queue-item=", html);
        Assert.DoesNotContain("data-admin-queue-badge", html);
    }

    [Fact]
    public async Task Switching_the_queue_off_brings_the_old_tiles_back_and_removes_the_card_and_badge()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.enabled", "false", null);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await OverviewAsync(owner);

        Assert.DoesNotContain("data-needs-you", html);
        Assert.DoesNotContain("data-admin-queue-badge", html);
        Assert.Contains("data-overview-item=\"claims\"", html);
        Assert.Contains("data-overview-item=\"codes\"", html);
    }

    [Fact]
    public async Task The_header_badge_follows_its_setting()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.header_badge", "false", null);
        var owner = await AdminSession.SignedInAsync(f);

        Assert.DoesNotContain("data-admin-queue-badge", await OverviewAsync(owner));
        Assert.Contains("data-needs-you", await OverviewAsync(owner));
    }

    [Fact]
    public async Task Snoozing_hides_the_item_into_the_fold_and_a_bad_choice_changes_nothing()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        Assert.Contains("name=\"hours\" value=\"24\"", await OverviewAsync(owner));
        Assert.Contains("name=\"hours\" value=\"168\"", await OverviewAsync(owner));

        var refused = await owner.PostFormAsync("/admin", "/admin/queue/snooze", new() { ["key"] = "codes.pending", ["hours"] = "5" });
        Assert.Equal(HttpStatusCode.Redirect, refused.StatusCode);
        Assert.Contains("data-queue=\"items\"", await OverviewAsync(owner));
        Assert.Contains("<li class=\"k-adm-queue-row k-adm-queue-row--Warn\" data-queue-item=\"codes.pending\"", await OverviewAsync(owner));

        var ok = await owner.PostFormAsync("/admin", "/admin/queue/snooze", new() { ["key"] = "codes.pending", ["hours"] = "24" });
        Assert.Equal("/admin?done=queue-snoozed", ok.Headers.Location!.OriginalString);
        var html = await OverviewAsync(owner);
        Assert.DoesNotContain("<li class=\"k-adm-queue-row k-adm-queue-row--Warn\" data-queue-item=\"codes.pending\"", html);
        Assert.Contains("data-queue=\"snoozed\"", html);
        Assert.Contains("data-queue-item=\"claims.open\"", html);

        var stored = await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<int>("SELECT count_at_snooze FROM admin_queue_snoozes WHERE item_key = 'codes.pending'");
        Assert.Equal(2, stored);
    }

    [Fact]
    public async Task Snoozing_is_owner_only_and_a_manager_sees_no_snooze_and_no_owner_only_item()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory()); // the manager signs in through the test endpoint
        await SeedAsync(f);
        var manager = await ManagerAsync(f);

        var html = await (await manager.GetAsync("/admin")).Content.ReadAsStringAsync();

        Assert.Contains("data-queue-item=\"codes.pending\"", html); // gift codes is a staff page
        Assert.DoesNotContain("data-queue-item=\"claims.open\"", html); // claims is owner only
        Assert.DoesNotContain("data-queue-item=\"removals.pending\"", html);
        Assert.DoesNotContain("/admin/queue/snooze", html);
        var post = await manager.PostFormAsync("/admin", "/admin/queue/snooze", new() { ["key"] = "codes.pending", ["hours"] = "24" });
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.Equal(0, await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM admin_queue_snoozes"));
    }

    [Fact]
    public async Task A_snooze_is_audited_as_admin_queue_snooze()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        await owner.PostFormAsync("/admin", "/admin/queue/snooze", new() { ["key"] = "codes.pending", ["hours"] = "168" });

        var n = await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'admin.queue-snooze'");
        Assert.Equal(1, n);
    }
}
