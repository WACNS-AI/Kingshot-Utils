using System.Net;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using static Kingshot_Utils.Tests.Admin.RenderedForm;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>
/// The owner's gift-code pages post what they render: each form is read off the page, changed the way an owner would and
/// posted with every field the page offered; the saved values and the visible effect are read back.
/// </summary>
public class GiftFormsTests
{
    private const string Gid = "123456789";

    private static List<string> Sorted(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    private static async Task<string> PageAsync(AdminSession owner, string url) =>
        await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

    [Fact]
    public async Task The_gift_code_page_forms_add_a_code_a_source_and_save_the_settings()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-codes");

        var add = One(html, "/admin/gift-codes/codes");
        Assert.Equal(Sorted("code", "expires"), add.Offered);
        await add.SubmitAsync(owner, "/admin/gift-codes", Changes(("code", "FORM01"), ("expires", "2026-12-31T08:45")));
        var code = (await env.Codes.FindAsync("FORM01"))!;
        Assert.Equal(new DateTime(2026, 12, 31, 8, 45, 0, DateTimeKind.Utc), code.ExpiresUtc);

        var source = One(html, "/admin/gift-codes/sources");
        Assert.Equal(Sorted("name", "url", "kind", "startMarker", "endMarker", "trusted", "robotsPermission", "robotsPermissionNote"), source.Offered);
        var added = await source.SubmitAsync(
            owner,
            "/admin/gift-codes",
            Changes(
                ("name", "Fan wiki"),
                ("url", "https://example.com/wiki-codes"),
                ("kind", "section-list"),
                ("startMarker", "Active codes"),
                ("endMarker", "Expired codes"),
                ("trusted", "true"),
                ("robotsPermission", "true"),
                ("robotsPermissionNote", "Wiki owner, by email, 2026-12-08")
            )
        );
        Assert.Equal("/admin/gift-codes?done=source-added", added.Headers.Location!.OriginalString);
        var saved = await env.SourceAsync("https://example.com/wiki-codes");
        Assert.Equal(("Fan wiki", "Active codes", "Expired codes", true), (saved.Name, saved.StartMarker, saved.EndMarker, saved.Trusted));
        Assert.Equal((true, "Wiki owner, by email, 2026-12-08"), (saved.RobotsPermission, saved.RobotsPermissionNote));

        // The source's row offers the owner the robots permission form; switching it on needs a note, off does not.
        html = await PageAsync(owner, "/admin/gift-codes");
        Assert.Contains($"data-source-robots=\"on\"", html);
        var robots = One(html, $"/admin/gift-codes/sources/{saved.Id}/robots");
        Assert.Equal(Sorted("permitted", "note"), robots.Offered);
        var noNote = await robots.SubmitAsync(owner, "/admin/gift-codes", Changes(("permitted", "true"), ("note", " ")));
        Assert.Equal("/admin/gift-codes?error=source-robots-note#sources", noNote.Headers.Location!.OriginalString);
        var off = await robots.SubmitAsync(owner, "/admin/gift-codes", Changes(("permitted", null), ("note", "Withdrawn 2026-12-09")));
        Assert.Equal("/admin/gift-codes?done=source-robots", off.Headers.Location!.OriginalString);
        Assert.Equal((false, "Withdrawn 2026-12-09"), ((await env.SourceAsync("https://example.com/wiki-codes")).RobotsPermission, (await env.SourceAsync("https://example.com/wiki-codes")).RobotsPermissionNote));

        html = await PageAsync(owner, "/admin/gift-codes");
        var settings = One(html, "/admin/gift-codes/settings");
        Assert.Equal(
            Sorted(
                "checkEnabled",
                "autoPublishAll",
                "expiryCheckEnabled",
                "intervalMinutes",
                "newBadgeHours",
                "ShowPast",
                "unavailableRetryHours",
                "fetchTimeoutSeconds",
                "expiryCheckHours",
                "expiryCheckPlayer",
                "redeemPageUrl",
                "intro"
            ),
            settings.Offered
        );
        var ok = await settings.SubmitAsync(
            owner,
            "/admin/gift-codes",
            Changes(
                ("checkEnabled", "true"),
                ("autoPublishAll", "true"),
                ("expiryCheckEnabled", "true"),
                ("intervalMinutes", "45"),
                ("newBadgeHours", "36"),
                ("ShowPast", "true"),
                ("unavailableRetryHours", "9"),
                ("fetchTimeoutSeconds", "40"),
                ("expiryCheckHours", "12"),
                ("expiryCheckPlayer", Gid),
                ("redeemPageUrl", "https://ks-giftcode.centurygame.com/"),
                ("intro", "Codes are checked twice a day")
            )
        );
        Assert.Equal("/admin/gift-codes?done=saved", ok.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (true, true, true, 45, 36, true, 9, 40, 12, Gid, "Codes are checked twice a day"),
            (
                s.GiftCodeCheckEnabled,
                s.GiftCodeAutoPublishAll,
                s.GiftCodeExpiryCheckEnabled,
                s.GiftCodeCheckIntervalMinutes,
                s.GiftCodeNewBadgeHours,
                s.GiftCodesShowPast,
                s.GiftCodeUnavailableRetryHours,
                s.GiftCodeFetchTimeoutSeconds,
                s.GiftCodeExpiryCheckHours,
                s.GiftCodeExpiryCheckPlayer,
                s.GiftCodesIntro
            )
        );

        // With the expiry check on and a code listed, the recheck form is on the page and asks the game again.
        html = await PageAsync(owner, "/admin/gift-codes");
        var recheck = await One(html, "/admin/gift-codes/codes/recheck-expiry").SubmitAsync(owner, "/admin/gift-codes");
        Assert.Equal("/admin/gift-codes?done=expiry-recheck#codes", recheck.Headers.Location!.OriginalString);

        // Source rows: each button posts its own form; the removals ask first.
        await One(html, $"/admin/gift-codes/sources/{saved.Id}/disable").SubmitAsync(owner, "/admin/gift-codes");
        await One(html, $"/admin/gift-codes/sources/{saved.Id}/untrust").SubmitAsync(owner, "/admin/gift-codes");
        var after = await env.SourceAsync("https://example.com/wiki-codes");
        Assert.False(after.Enabled);
        Assert.False(after.Trusted);

        var end = One(html, $"/admin/gift-codes/codes/{code.Id}/end");
        Assert.True(end.InsideConfirm);
        await end.SubmitAsync(owner, "/admin/gift-codes");
        Assert.Empty(await env.Codes.ActiveAsync());
        var remove = One(html, $"/admin/gift-codes/sources/{saved.Id}/remove");
        Assert.True(remove.InsideConfirm);
        await remove.SubmitAsync(owner, "/admin/gift-codes");
        Assert.DoesNotContain(await env.Sources.AllAsync(), x => x.Url == "https://example.com/wiki-codes");
    }

    [Fact]
    public async Task The_check_now_form_runs_the_sources_and_logs_a_run()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-codes");

        var run = await One(html, "/admin/gift-codes/run").SubmitAsync(owner, "/admin/gift-codes");
        Assert.Equal("/admin/gift-codes?done=checked#runs", run.Headers.Location!.OriginalString);
        Assert.Single(await env.Checks.RecentRunsAsync(5));
    }

    [Fact]
    public async Task The_queue_forms_approve_reject_and_approve_them_all()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);
        await env.Codes.RecordFoundAsync("QUEUED02", null, "Beebom", null, publish: false);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-codes");
        var q1 = (await env.Codes.FindAsync("QUEUED01"))!.Id;
        var q2 = (await env.Codes.FindAsync("QUEUED02"))!.Id;

        await One(html, $"/admin/gift-codes/codes/{q1}/approve").SubmitAsync(owner, "/admin/gift-codes");
        var reject = One(html, $"/admin/gift-codes/codes/{q2}/reject");
        Assert.True(reject.InsideConfirm);
        await reject.SubmitAsync(owner, "/admin/gift-codes");
        Assert.Equal(["QUEUED01"], (await env.Codes.ActiveAsync()).Select(c => c.Code));
        Assert.Empty(await env.Codes.PendingAsync());
    }

    [Fact]
    public async Task The_approve_all_form_publishes_the_queue_once_a_player_can_test_the_codes()
    {
        using var env = new RedeemEnv();
        await env.Codes.RecordFoundAsync("GOOD001", RedeemEnv.T0.UtcDateTime.AddHours(1), "source", null, publish: false);
        env.KnowPlayer(Gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-codes");

        var approved = await One(html, "/admin/gift-codes/codes/approve-all").SubmitAsync(owner, "/admin/gift-codes");
        Assert.Equal("/admin/gift-codes?done=approved-all#queue", approved.Headers.Location!.OriginalString);
        Assert.Empty(await env.Codes.PendingAsync());
    }

    [Fact]
    public async Task The_limits_form_saves_every_setting_it_offers_and_leaves_the_proxy_settings_alone()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var settingsService = env.Get<ISiteSettingsService>();
        var before = await settingsService.GetAsync();
        var html = await PageAsync(owner, "/admin/gift-redeem/limits");

        var form = One(html, "/admin/gift-redeem/limits");
        Assert.Equal(
            Sorted(
                "enabled",
                "perMinute",
                "maxRetries",
                "retryDelayMinutes",
                "parallelCalls",
                "proxyMaxRestMinutes",
                "pauseAfterInvalid",
                "syncHours",
                "rosterSyncPaused",
                "syncLeavers",
                "whoMayRegister",
                "allianceTags",
                "recaptchaEnabled",
                "recaptchaKind",
                "recaptchaSiteKey",
                "recaptchaSecret",
                "recaptchaMinScore",
                "endpoint",
                "signingKey"
            ),
            form.Offered
        );
        var saved = await form.SubmitAsync(
            owner,
            "/admin/gift-redeem/limits",
            Changes(
                ("enabled", "true"),
                ("perMinute", "25"),
                ("maxRetries", "4"),
                ("retryDelayMinutes", "7"),
                ("parallelCalls", "6"),
                ("proxyMaxRestMinutes", "45"),
                ("pauseAfterInvalid", "5"),
                ("syncHours", "18"),
                ("rosterSyncPaused", "true"),
                ("syncLeavers", "Remove"),
                ("whoMayRegister", "HomeKingdom"),
                ("allianceTags", "AAA, bbb"),
                ("recaptchaEnabled", "true"),
                ("recaptchaKind", "Score"),
                ("recaptchaSiteKey", "form-site-key"),
                ("recaptchaSecret", "form-secret"),
                ("recaptchaMinScore", "0.7"),
                ("endpoint", "https://example.com/api/gift_code"),
                ("signingKey", "key-from-the-form")
            )
        );
        Assert.Equal("/admin/gift-redeem/limits?done=saved", saved.Headers.Location!.OriginalString);
        var s = await settingsService.GetAsync();
        Assert.Equal(
            (true, 25, 4, 7, 6, 45, 5, 18, true, GiftRedeemLeaverAction.Remove, GiftRedeemAudience.HomeKingdom),
            (
                s.GiftRedeemEnabled,
                s.GiftRedeemPerMinute,
                s.GiftRedeemMaxRetries,
                s.GiftRedeemRetryDelayMinutes,
                s.GiftRedeemParallelCalls,
                s.GiftRedeemProxyMaxRestMinutes,
                s.GiftRedeemPauseAfterInvalid,
                s.GiftRedeemSyncHours,
                s.RosterSyncPaused,
                s.GiftRedeemSyncLeavers,
                s.GiftRedeemWhoMayRegister
            )
        );
        Assert.Equal(["AAA", "bbb"], s.GiftRedeemAllianceTags);
        Assert.Equal(
            (true, RecaptchaKind.Score, "form-site-key", 0.7),
            (s.RecaptchaEnabled, s.RecaptchaKind, s.RecaptchaSiteKey, s.RecaptchaMinScore)
        );
        Assert.Equal(("https://example.com/api/gift_code", "key-from-the-form"), (s.GiftRedeemEndpoint, s.GiftRedeemSigningKey));
        // Saving the limits never touches the proxy settings or the "use direct" switch.
        Assert.Equal(
            (before.GiftRedeemUseDirect, before.GiftRedeemProxyCheckUrl, before.GiftRedeemProxyCheckSeconds, before.GiftRedeemProxyCheckParallel, before.GiftRedeemProxyMax, before.GiftRedeemProxySourceSeconds),
            (s.GiftRedeemUseDirect, s.GiftRedeemProxyCheckUrl, s.GiftRedeemProxyCheckSeconds, s.GiftRedeemProxyCheckParallel, s.GiftRedeemProxyMax, s.GiftRedeemProxySourceSeconds)
        );

        // The page offers the saved values back, and the secret stays out of it.
        var again = await PageAsync(owner, "/admin/gift-redeem/limits");
        var form2 = One(again, "/admin/gift-redeem/limits");
        Assert.Equal(
            ("25", "Remove", "HomeKingdom", "AAA, bbb"),
            (form2.ValueOf("perMinute"), form2.ValueOf("syncLeavers"), form2.ValueOf("whoMayRegister"), form2.ValueOf("allianceTags"))
        );
        Assert.DoesNotContain("form-secret", again);
    }

    [Fact]
    public async Task The_proxy_settings_form_and_the_direct_switch_save_only_their_own_fields()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var settingsService = env.Get<ISiteSettingsService>();
        var before = await settingsService.GetAsync();

        var proxies = await PageAsync(owner, "/admin/gift-redeem/proxies");
        var form = One(proxies, "/admin/gift-redeem/proxies/settings");
        Assert.Equal(Sorted("proxyCheckUrl", "proxyCheckSeconds", "proxyCheckParallel", "proxyMax", "proxySourceSeconds"), form.Offered);
        var saved = await form.SubmitAsync(
            owner,
            "/admin/gift-redeem/proxies",
            Changes(
                ("proxyCheckUrl", "https://check.example.com/"),
                ("proxyCheckSeconds", "11"),
                ("proxyCheckParallel", "9"),
                ("proxyMax", "70"),
                ("proxySourceSeconds", "20")
            )
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=saved#proxy-settings", saved.Headers.Location!.OriginalString);
        var s = await settingsService.GetAsync();
        Assert.Equal(("https://check.example.com/", 11, 9, 70, 20), (s.GiftRedeemProxyCheckUrl, s.GiftRedeemProxyCheckSeconds, s.GiftRedeemProxyCheckParallel, s.GiftRedeemProxyMax, s.GiftRedeemProxySourceSeconds));
        Assert.Equal(
            (before.GiftRedeemEnabled, before.GiftRedeemPerMinute, before.GiftRedeemMaxRetries, before.GiftRedeemEndpoint, before.GiftRedeemUseDirect),
            (s.GiftRedeemEnabled, s.GiftRedeemPerMinute, s.GiftRedeemMaxRetries, s.GiftRedeemEndpoint, s.GiftRedeemUseDirect)
        );

        var exits = await PageAsync(owner, "/admin/gift-redeem/exits");
        var direct = One(exits, "/admin/gift-redeem/exits/direct");
        Assert.Equal(Sorted("useDirect"), direct.Offered);
        var flipped = await direct.SubmitAsync(owner, "/admin/gift-redeem/exits", Changes(("useDirect", "true")));
        Assert.Equal("/admin/gift-redeem/exits?done=saved", flipped.Headers.Location!.OriginalString);
        var after = await settingsService.GetAsync();
        Assert.True(after.GiftRedeemUseDirect);
        Assert.Equal((s.GiftRedeemProxyCheckUrl, s.GiftRedeemPerMinute), (after.GiftRedeemProxyCheckUrl, after.GiftRedeemPerMinute));
    }

    [Fact]
    public async Task A_wrong_value_on_either_settings_page_is_refused_and_shown_on_that_page()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var limits = await PageAsync(owner, "/admin/gift-redeem/limits");
        var refusedLimits = await One(limits, "/admin/gift-redeem/limits").SubmitAsync(owner, "/admin/gift-redeem/limits", Changes(("perMinute", "999")));
        Assert.Equal(HttpStatusCode.BadRequest, refusedLimits.StatusCode);
        Assert.Contains("data-admin-errors=\"PerMinute\"", await refusedLimits.Content.ReadAsStringAsync());

        var proxies = await PageAsync(owner, "/admin/gift-redeem/proxies");
        var refusedProxies = await One(proxies, "/admin/gift-redeem/proxies/settings").SubmitAsync(owner, "/admin/gift-redeem/proxies", Changes(("proxyMax", "0")));
        Assert.Equal(HttpStatusCode.BadRequest, refusedProxies.StatusCode);
        Assert.Contains("data-admin-errors=\"ProxyMax\"", await refusedProxies.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_redeem_page_forms_add_ids_a_roster_a_sync_and_manage_each_id()
    {
        using var env = new RedeemEnv();
        // The roster adds more IDs than one default page holds, and the first-registered ID is the oldest.
        var pageSettings = env.Get<ISiteSettingsService>();
        await pageSettings.SaveAsync((await pageSettings.GetAsync()) with { AdminListPageSize = SiteSettings.MaxListPageSize });
        env.MightPulse.Alliance.Returns(TestFixtures.Load<Kingshot_Utils.MightPulse.Dtos.AllianceDto>("alliance_full.json"));
        env.KnowPlayer(Gid, name: "Ann");
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-redeem");

        var ids = One(html, "/admin/gift-redeem/players/add");
        Assert.Equal(Sorted("ids"), ids.Offered);
        var added = await ids.SubmitAsync(owner, "/admin/gift-redeem", Changes(("ids", Gid)));
        Assert.StartsWith("/admin/gift-redeem?done=players-added&n=1", added.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync(Gid));

        var roster = One(html, "/admin/gift-redeem/roster");
        Assert.Equal(Sorted("kid", "tag"), roster.Offered);
        var registered = await roster.SubmitAsync(owner, "/admin/gift-redeem", Changes(("kid", "1241"), ("tag", "NAM")));
        Assert.StartsWith("/admin/gift-redeem?done=roster&n=", registered.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync("182042648"));
        // The roster form's second button posts the same two fields to the sync address.
        var sync = await roster.SubmitAsync(
            owner,
            "/admin/gift-redeem",
            Changes(("kid", "1241"), ("tag", "NAM")),
            action: "/admin/gift-redeem/sync"
        );
        Assert.Equal("/admin/gift-redeem?done=sync-added", sync.Headers.Location!.OriginalString);
        Assert.Equal(["1241/NAM"], (await env.Get<ISiteSettingsService>().GetAsync()).GiftRedeemSyncAlliances);

        html = await PageAsync(owner, "/admin/gift-redeem");
        await One(html, $"/admin/gift-redeem/players/{Gid}/pause").SubmitAsync(owner, "/admin/gift-redeem");
        Assert.True((await env.Players.GetAsync(Gid))!.Paused);
        html = await PageAsync(owner, "/admin/gift-redeem");
        await One(html, $"/admin/gift-redeem/players/{Gid}/resume").SubmitAsync(owner, "/admin/gift-redeem");
        Assert.False((await env.Players.GetAsync(Gid))!.Paused);

        await One(html, "/admin/gift-redeem/pause").SubmitAsync(owner, "/admin/gift-redeem");
        Assert.Equal(GiftRedeemService.PauseOwner, (await env.Queue.StateAsync()).PauseReason);
        html = await PageAsync(owner, "/admin/gift-redeem");
        await One(html, "/admin/gift-redeem/resume").SubmitAsync(owner, "/admin/gift-redeem");
        Assert.Null((await env.Queue.StateAsync()).PauseReason);

        html = await PageAsync(owner, "/admin/gift-redeem");
        var syncNow = await One(html, "/admin/gift-redeem/sync/run").SubmitAsync(owner, "/admin/gift-redeem");
        Assert.StartsWith("/admin/gift-redeem?done=synced", syncNow.Headers.Location!.OriginalString);

        html = await PageAsync(owner, "/admin/gift-redeem");
        var drop = One(html, "/admin/gift-redeem/sync/remove");
        Assert.Equal(Sorted("entry"), drop.Offered);
        Assert.True(drop.InsideConfirm);
        var dropped = await drop.SubmitAsync(owner, "/admin/gift-redeem");
        Assert.Equal("/admin/gift-redeem?done=sync-removed", dropped.Headers.Location!.OriginalString);
        Assert.Empty((await env.Get<ISiteSettingsService>().GetAsync()).GiftRedeemSyncAlliances);


        var removeId = One(html, $"/admin/gift-redeem/players/{Gid}/remove");
        Assert.True(removeId.InsideConfirm);
        await removeId.SubmitAsync(owner, "/admin/gift-redeem");
        Assert.Null(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task The_players_filter_is_a_get_form_with_its_own_fields()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid, name: "Ann");
        env.KnowPlayer("987654321", name: "Bo");
        foreach (var (id, name) in new[] { (Gid, "Ann"), ("987654321", "Bo") })
            await env.Db.ExecuteAsync(
                "INSERT INTO gift_code_players (governor_id, kid, nickname, alliance_tag, source, paused, created_utc, updated_utc) VALUES (@id, 1241, @name, 'NAM', 'owner', 0, @now, @now)",
                new { id, name, now = RedeemEnv.T0.UtcDateTime }
            );
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-redeem");

        var filter = One(html, "/admin/gift-redeem#players");
        Assert.Equal("get", filter.Method);
        Assert.Equal(Sorted("pq", "ps", "psrc"), filter.Offered); // the proxy filter lives on its own page now
        var result = await PageAsync(owner, "/admin/gift-redeem?pq=Bo");
        Assert.Contains("data-players-matches=\"1\"", result);
        Assert.Contains("data-player=\"987654321\"", result);
        Assert.DoesNotContain($"data-player=\"{Gid}\"", result);
    }

    [Fact]
    public async Task The_proxy_forms_import_a_list_stop_a_run_dismiss_its_result_and_each_row_removes_its_proxy()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await PageAsync(owner, "/admin/gift-redeem/proxies");

        var import = One(html, "/admin/gift-redeem/proxies/import");
        Assert.Equal(Sorted("proxies", "file", "urls", "type"), import.Offered);
        var started = await import.SubmitAsync(
            owner,
            "/admin/gift-redeem/proxies",
            Changes(("proxies", "203.0.113.7:1080\n203.0.113.8:1080"), ("urls", ""), ("type", "socks5"))
        );
        Assert.Equal("/admin/gift-redeem/proxies?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        await env.Get<RedeemProxyTasks>().Completion;

        // The finished run's notice has a Dismiss form.
        html = await PageAsync(owner, "/admin/gift-redeem/proxies");
        var dismissed = await One(html, "/admin/gift-redeem/proxies/dismiss").SubmitAsync(owner, "/admin/gift-redeem/proxies");
        Assert.Equal("/admin/gift-redeem/proxies#proxies", dismissed.Headers.Location!.OriginalString);

        html = await PageAsync(owner, "/admin/gift-redeem/proxies");
        var list = env.Get<RedeemProxyList>();
        var entries = list.Entries(await env.Get<ISiteSettingsService>().GetAsync());
        Assert.Equal(2, entries.Count);

        // The filter is a GET form with its own three fields.
        var filter = One(html, "/admin/gift-redeem/proxies#proxies");
        Assert.Equal("get", filter.Method);
        Assert.Contains("xq", filter.Offered);
        Assert.Contains("xs", filter.Offered);
        Assert.Contains("xt", filter.Offered);

        await One(html, "/admin/gift-redeem/proxies/check").SubmitAsync(owner, "/admin/gift-redeem/proxies");
        await env.Get<RedeemProxyTasks>().Completion;
        var prune = One(html, "/admin/gift-redeem/proxies/prune");
        Assert.True(prune.InsideConfirm);
        await prune.SubmitAsync(owner, "/admin/gift-redeem/proxies");
        await env.Get<RedeemProxyTasks>().Completion;
        var removeRow = One(html, $"/admin/gift-redeem/proxies/{entries[0].Proxy.Id}/remove");
        Assert.True(removeRow.InsideConfirm);
        await removeRow.SubmitAsync(owner, "/admin/gift-redeem/proxies");
        Assert.Single(list.Entries(await env.Get<ISiteSettingsService>().GetAsync()));
        var clear = One(html, "/admin/gift-redeem/proxies/clear");
        Assert.True(clear.InsideConfirm);
        await clear.SubmitAsync(owner, "/admin/gift-redeem/proxies");
        Assert.Empty(list.Entries(await env.Get<ISiteSettingsService>().GetAsync()));
    }

    [Fact]
    public async Task The_stop_form_of_a_running_check_ends_it_and_asks_first()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var gate = new TaskCompletionSource();
        env.ProxyCheck.Hold = gate.Task;
        await owner.PostFormAsync(
            "/admin/gift-redeem",
            "/admin/gift-redeem/proxies/import",
            new() { ["proxies"] = "203.0.113.7:8080\n203.0.113.8:8080" }
        );
        var tasks = env.Get<RedeemProxyTasks>();
        Assert.True(tasks.Running);

        var html = await PageAsync(owner, "/admin/gift-redeem/proxies");
        var stop = One(html, "/admin/gift-redeem/proxies/stop");
        Assert.True(stop.InsideConfirm);
        // While it runs, prune and clear are disabled twins, not forms.
        Assert.Empty(With(html, "/admin/gift-redeem/proxies/prune"));
        Assert.Empty(With(html, "/admin/gift-redeem/proxies/clear"));
        await stop.SubmitAsync(owner, "/admin/gift-redeem/proxies");
        await tasks.Completion;
        Assert.True(tasks.Status!.Stopped);
        Assert.False(tasks.Running);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/admin/gift-redeem/proxies")).StatusCode);
    }
}
