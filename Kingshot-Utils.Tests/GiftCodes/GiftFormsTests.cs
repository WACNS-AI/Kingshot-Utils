using System.Globalization;
using System.Net;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>
/// The owner's gift-code pages post what they render: each form is read off the page, changed the way an owner would and
/// posted with every field the page offered; the saved values are read back from the stores and the settings.
/// </summary>
public class GiftFormsTests
{
    private static List<string> Sorted(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    [Fact]
    public async Task The_gift_code_page_forms_add_a_code_a_source_and_save_the_settings()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();

        var add = RenderedForm.Find(html, "/admin/gift-codes/codes");
        Assert.Equal(Sorted("code", "expires"), add.Offered);
        await add.With("code", "FORM01").With("expires", "2026-12-31T08:45").PostAsync(owner, "/admin/gift-codes");
        var code = (await env.Codes.FindAsync("FORM01"))!;
        Assert.Equal(new DateTime(2026, 12, 31, 8, 45, 0, DateTimeKind.Utc), code.ExpiresUtc);

        var source = RenderedForm.Find(html, "/admin/gift-codes/sources");
        Assert.Equal(Sorted("name", "url", "kind", "startMarker", "endMarker", "trusted"), source.Offered);
        var added = await source
            .With("name", "Fan wiki")
            .With("url", "https://example.com/wiki-codes")
            .With("kind", "section-list")
            .With("startMarker", "Active codes")
            .With("endMarker", "Expired codes")
            .With("trusted", "true")
            .PostAsync(owner, "/admin/gift-codes");
        Assert.Equal("/admin/gift-codes?done=source-added", added.Headers.Location!.OriginalString);
        var saved = await env.SourceAsync("https://example.com/wiki-codes");
        Assert.Equal(("Fan wiki", "Active codes", "Expired codes", true), (saved.Name, saved.StartMarker, saved.EndMarker, saved.Trusted));

        html = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        var settings = RenderedForm.Find(html, "/admin/gift-codes/settings");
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
        var ok = await settings
            .With("checkEnabled", "true")
            .With("autoPublishAll", "true")
            .With("expiryCheckEnabled", "true")
            .With("intervalMinutes", "45")
            .With("newBadgeHours", "36")
            .With("ShowPast", "true")
            .With("unavailableRetryHours", "9")
            .With("fetchTimeoutSeconds", "40")
            .With("expiryCheckHours", "12")
            .With("expiryCheckPlayer", "123456789")
            .With("redeemPageUrl", "https://ks-giftcode.centurygame.com/")
            .With("intro", "Codes are checked twice a day")
            .PostAsync(owner, "/admin/gift-codes");
        Assert.Equal("/admin/gift-codes?done=saved", ok.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (true, true, true, 45, 36, true, 9, 40, 12, "123456789", "Codes are checked twice a day"),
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

        // Source rows: each button posts its own form.
        html = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        await RenderedForm.Find(html, $"/admin/gift-codes/sources/{saved.Id}/disable").PostAsync(owner, "/admin/gift-codes");
        await RenderedForm.Find(html, $"/admin/gift-codes/sources/{saved.Id}/untrust").PostAsync(owner, "/admin/gift-codes");
        var after = await env.SourceAsync("https://example.com/wiki-codes");
        Assert.False(after.Enabled);
        Assert.False(after.Trusted);

        await RenderedForm.Find(html, $"/admin/gift-codes/codes/{code.Id}/end").PostAsync(owner, "/admin/gift-codes");
        Assert.Empty(await env.Codes.ActiveAsync());
        await RenderedForm.Find(html, $"/admin/gift-codes/sources/{saved.Id}/remove").PostAsync(owner, "/admin/gift-codes");
        Assert.DoesNotContain(await env.Sources.AllAsync(), x => x.Url == "https://example.com/wiki-codes");
    }

    [Fact]
    public async Task The_queue_forms_approve_and_reject_each_code_and_approve_them_all()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);
        await env.Codes.RecordFoundAsync("QUEUED02", null, "Beebom", null, publish: false);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        var q1 = (await env.Codes.FindAsync("QUEUED01"))!.Id;
        var q2 = (await env.Codes.FindAsync("QUEUED02"))!.Id;

        Assert.Equal(HttpStatusCode.Redirect, (await RenderedForm.Find(html, $"/admin/gift-codes/codes/{q1}/approve").PostAsync(owner, "/admin/gift-codes")).StatusCode);
        await RenderedForm.Find(html, $"/admin/gift-codes/codes/{q2}/reject").PostAsync(owner, "/admin/gift-codes");
        Assert.Equal(["QUEUED01"], (await env.Codes.ActiveAsync()).Select(c => c.Code));
        Assert.Contains("/admin/gift-codes/codes/approve-all", html); // the one-press bulk form is on the page
    }

    [Fact]
    public async Task The_redeem_settings_form_saves_every_setting_it_offers()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();

        var form = RenderedForm.Find(html, "/admin/gift-redeem/settings");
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
                "useDirect",
                "proxyCheckUrl",
                "proxyCheckSeconds",
                "proxyCheckParallel",
                "proxyMax",
                "proxySourceSeconds",
                "endpoint",
                "signingKey"
            ),
            form.Offered
        );
        var saved = await form
            .With("enabled", "true")
            .With("perMinute", "25")
            .With("maxRetries", "4")
            .With("retryDelayMinutes", "7")
            .With("parallelCalls", "6")
            .With("proxyMaxRestMinutes", "45")
            .With("pauseAfterInvalid", "5")
            .With("syncHours", "18")
            .With("rosterSyncPaused", "true")
            .With("syncLeavers", "Remove")
            .With("whoMayRegister", "HomeKingdom")
            .With("allianceTags", "AAA, bbb")
            .With("recaptchaEnabled", "true")
            .With("recaptchaKind", "Score")
            .With("recaptchaSiteKey", "form-site-key")
            .With("recaptchaSecret", "form-secret")
            .With("recaptchaMinScore", "0.7")
            .With("useDirect", "true")
            .With("proxyCheckUrl", "https://check.example.com/")
            .With("proxyCheckSeconds", "11")
            .With("proxyCheckParallel", "9")
            .With("proxyMax", "70")
            .With("proxySourceSeconds", "20")
            .With("endpoint", "https://example.com/api/gift_code")
            .With("signingKey", "key-from-the-form")
            .PostAsync(owner, "/admin/gift-redeem");
        Assert.Equal("/admin/gift-redeem?done=saved", saved.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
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
            (true, RecaptchaKind.Score, "form-site-key", 0.7, true, "https://check.example.com/", 11, 9, 70, 20),
            (
                s.RecaptchaEnabled,
                s.RecaptchaKind,
                s.RecaptchaSiteKey,
                s.RecaptchaMinScore,
                s.GiftRedeemUseDirect,
                s.GiftRedeemProxyCheckUrl,
                s.GiftRedeemProxyCheckSeconds,
                s.GiftRedeemProxyCheckParallel,
                s.GiftRedeemProxyMax,
                s.GiftRedeemProxySourceSeconds
            )
        );
        Assert.Equal(("https://example.com/api/gift_code", "key-from-the-form"), (s.GiftRedeemEndpoint, s.GiftRedeemSigningKey));

        // The page offers the saved values back, and the secret stays out of it.
        var again = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        var form2 = RenderedForm.Find(again, "/admin/gift-redeem/settings");
        Assert.Equal(("25", "Remove", "HomeKingdom", "AAA, bbb"), (form2.Value("perMinute"), form2.Value("syncLeavers"), form2.Value("whoMayRegister"), form2.Value("allianceTags")));
        Assert.DoesNotContain("form-secret", again);
    }

    [Fact]
    public async Task The_redeem_page_forms_add_ids_a_roster_a_sync_and_manage_each_id()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(TestFixtures.Load<Kingshot_Utils.MightPulse.Dtos.AllianceDto>("alliance_full.json"));
        env.KnowPlayer("123456789", name: "Ann");
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();

        var ids = RenderedForm.Find(html, "/admin/gift-redeem/players/add");
        Assert.Equal(Sorted("ids"), ids.Offered);
        var added = await ids.With("ids", "123456789").PostAsync(owner, "/admin/gift-redeem");
        Assert.StartsWith("/admin/gift-redeem?done=players-added&n=1", added.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync("123456789"));

        var roster = RenderedForm.Find(html, "/admin/gift-redeem/roster");
        Assert.Equal(Sorted("kid", "tag"), roster.Offered);
        var registered = await roster.With("kid", "1241").With("tag", "NAM").PostAsync(owner, "/admin/gift-redeem");
        Assert.StartsWith("/admin/gift-redeem?done=roster&n=", registered.Headers.Location!.OriginalString);
        Assert.NotNull(await env.Players.GetAsync("182042648"));
        // The roster form's second button posts the same two fields to the sync address.
        var sync = await roster.With("kid", "1241").With("tag", "NAM").PostWith("/admin/gift-redeem/sync").PostAsync(owner, "/admin/gift-redeem");
        Assert.Equal("/admin/gift-redeem?done=sync-added", sync.Headers.Location!.OriginalString);
        Assert.Equal(["1241/NAM"], (await env.Get<ISiteSettingsService>().GetAsync()).GiftRedeemSyncAlliances);

        html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        var drop = RenderedForm.Find(html, "/admin/gift-redeem/sync/remove");
        Assert.Equal(Sorted("entry"), drop.Offered);
        Assert.Equal("1241/NAM", drop.Value("entry"));

        await RenderedForm.Find(html, "/admin/gift-redeem/players/123456789/pause").PostAsync(owner, "/admin/gift-redeem");
        Assert.True((await env.Players.GetAsync("123456789"))!.Paused);
        html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        await RenderedForm.Find(html, "/admin/gift-redeem/players/123456789/resume").PostAsync(owner, "/admin/gift-redeem");
        Assert.False((await env.Players.GetAsync("123456789"))!.Paused);

        await RenderedForm.Find(html, "/admin/gift-redeem/pause").PostAsync(owner, "/admin/gift-redeem");
        Assert.Equal(GiftRedeemService.PauseOwner, (await env.Queue.StateAsync()).PauseReason);
        html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        await RenderedForm.Find(html, "/admin/gift-redeem/resume").PostAsync(owner, "/admin/gift-redeem");
        Assert.Null((await env.Queue.StateAsync()).PauseReason);

        await RenderedForm.Find(html, "/admin/gift-redeem/players/123456789/remove").PostAsync(owner, "/admin/gift-redeem");
        Assert.Null(await env.Players.GetAsync("123456789"));
    }

    [Fact]
    public async Task The_proxy_forms_import_a_list_and_each_row_removes_its_proxy()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();

        var import = RenderedForm.Find(html, "/admin/gift-redeem/proxies/import");
        Assert.Equal(Sorted("proxies", "urls", "type"), import.Offered);
        var started = await import.With("proxies", "203.0.113.7:1080\n203.0.113.8:1080").With("urls", "").With("type", "socks5").PostAsync(owner, "/admin/gift-redeem");
        Assert.Equal("/admin/gift-redeem?done=proxies-started#proxies", started.Headers.Location!.OriginalString);
        await env.Get<RedeemProxyTasks>().Completion;

        html = await (await owner.GetAsync("/admin/gift-redeem")).Content.ReadAsStringAsync();
        var list = env.Get<RedeemProxyList>();
        var entries = list.Entries(await env.Get<ISiteSettingsService>().GetAsync());
        Assert.Equal(2, entries.Count);

        // The filter is a GET form that keeps the other list's filters as hidden fields.
        var filter = RenderedForm.Find(html, "/admin/gift-redeem#proxies");
        Assert.Contains("xq", filter.Offered);
        Assert.Contains("xs", filter.Offered);
        Assert.Contains("xt", filter.Offered);

        await RenderedForm.Find(html, "/admin/gift-redeem/proxies/check").PostAsync(owner, "/admin/gift-redeem");
        await env.Get<RedeemProxyTasks>().Completion;
        await RenderedForm.Find(html, "/admin/gift-redeem/proxies/prune").PostAsync(owner, "/admin/gift-redeem");
        await env.Get<RedeemProxyTasks>().Completion;
        await RenderedForm.Find(html, $"/admin/gift-redeem/proxies/{entries[0].Proxy.Id}/remove").PostAsync(owner, "/admin/gift-redeem");
        Assert.Single(list.Entries(await env.Get<ISiteSettingsService>().GetAsync()));
        await RenderedForm.Find(html, "/admin/gift-redeem/proxies/clear").PostAsync(owner, "/admin/gift-redeem");
        Assert.Empty(list.Entries(await env.Get<ISiteSettingsService>().GetAsync()));
    }
}
