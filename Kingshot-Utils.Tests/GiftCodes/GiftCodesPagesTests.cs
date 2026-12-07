using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Microsoft.AspNetCore.Mvc.Testing;
using static Kingshot_Utils.Tests.GiftCodes.GiftCodeEnv;

namespace Kingshot_Utils.Tests.GiftCodes;

public class GiftCodesPagesTests
{
    private static async Task<string> GetHtml(GiftCodeEnv env, string url, string? culture = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (culture is not null)
            req.Headers.Add("Cookie", $".AspNetCore.Culture=c%3D{culture}%7Cuic%3D{culture}");
        var res = await env.Site.CreateClient().SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task Lists_active_codes_with_copy_and_new_badge()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("OLDER01", new DateTime(2026, 12, 31, 23, 59, 0, DateTimeKind.Utc));
        env.Clock.Advance(TimeSpan.FromHours(49)); // past the 48-hour "new" window
        await env.Codes.AddByOwnerAsync("FRESH01", null);

        var html = await GetHtml(env, "/gift-codes");

        Assert.Contains("data-giftcode=\"FRESH01\"", html);
        Assert.Contains("data-copy=\"OLDER01\"", html);
        Assert.Contains("datetime=\"2026-12-31T23:59:00Z\"", html);
        Assert.Equal(1, html.Split("data-giftcode-new").Length - 1); // only FRESH01
        Assert.True(html.IndexOf("FRESH01", StringComparison.Ordinal) < html.IndexOf("OLDER01", StringComparison.Ordinal)); // newest first
        Assert.Contains("href=\"https://ks-giftcode.centurygame.com/\"", html);
        Assert.Contains("href=\"/gift-codes\"", html); // in the nav
    }

    [Fact]
    public async Task Copy_button_has_idle_copied_and_failed_states_and_loads_its_module()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("STATE01", null);

        var html = await GetHtml(env, "/gift-codes");

        Assert.Contains("class=\"k-giftcode__copy\" data-copy=\"STATE01\"", html);
        Assert.Contains("k-giftcode__label--idle", html);
        Assert.Contains("k-giftcode__label--done", html);
        Assert.Contains("k-giftcode__label--failed", html);
        Assert.Contains("/js/k/copy-state.js", html);
        Assert.Contains("/js/k/core.js", html);
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html); // no old classes
    }

    [Fact]
    public async Task Each_code_says_when_it_was_found_and_the_page_says_how_fresh_it_is()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("FOUND01", null);
        env.Clock.Advance(TimeSpan.FromHours(3));

        var html = await GetHtml(env, "/gift-codes");

        Assert.Matches(@"k-giftcode__found""[^>]*>\s*<span[^>]*>Found</span>\s*<time[^>]*data-local=""both""", html);
        Assert.Contains("k-data-status__age", html);
        Assert.Contains("Updated 3 hours ago", html);
    }

    [Fact]
    public async Task Missing_expiry_says_no_expiry_known_in_words()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("NOEXP01", null);

        var html = await GetHtml(env, "/gift-codes");

        Assert.Contains("<span data-giftcode-no-expiry>No expiry known</span>", html);
        Assert.DoesNotContain(">—</span>", html.Split("data-giftcode-no-expiry")[1].Split("</li>")[0]);
    }

    [Fact]
    public async Task Queued_codes_are_not_public_and_empty_state_shows()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);

        var html = await GetHtml(env, "/gift-codes");

        Assert.DoesNotContain("QUEUED01", html);
        Assert.Contains("data-giftcodes-empty", html);
    }

    [Fact]
    public async Task Hidden_feature_is_404_and_not_in_nav()
    {
        using var env = new GiftCodeEnv();
        await env.Get<FeatureAccessStore>().SaveAsync(GiftCodeFeatures.List, Audiences.Off);

        Assert.Equal(HttpStatusCode.NotFound, (await env.Site.CreateClient().GetAsync("/gift-codes")).StatusCode);
        var home = await (await env.Site.CreateClient().GetAsync("/privacy")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("href=\"/gift-codes\"", home);
    }

    [Fact]
    public async Task Owner_text_replaces_the_lede()
    {
        using var env = new GiftCodeEnv();
        await env.Configure(s => s with { GiftCodesIntro = "Ask in alliance chat if a code fails." });

        Assert.Contains("Ask in alliance chat if a code fails.", await GetHtml(env, "/gift-codes"));
    }

    [Fact]
    public async Task Arabic_page_renders()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("VIP777", null);

        var html = await GetHtml(env, "/gift-codes", "ar");

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("رموز الهدايا", html);
        Assert.Contains("الرموز النشطة", html); // hero label
        Assert.Contains("<code class=\"k-giftcode__text\" dir=\"ltr\" style=\"--k-len:6\">VIP777</code>", html);
    }

    [Fact]
    public async Task Long_codes_are_sized_by_length_and_stay_on_one_line()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("FORTHEKINGDOM", null);
        await env.Codes.AddByOwnerAsync("A" + new string('B', 39), null);

        var html = await GetHtml(env, "/gift-codes");

        Assert.Contains("style=\"--k-len:13\"", html);
        Assert.Contains("style=\"--k-len:40\"", html);
        Assert.DoesNotContain("giftcode-copy", html); // old markup gone
    }

    [Fact]
    public async Task Active_codes_are_paged_by_the_active_page_size_setting()
    {
        using var env = new GiftCodeEnv();
        Assert.True((await env.Get<ISettings>().SetAsync("giftcodes.page.active_page_size", "5", "test")).Ok);
        for (var i = 1; i <= 12; i++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(1));
            await env.Codes.AddByOwnerAsync($"CODE{i:000}", null);
        }

        var p1 = await GetHtml(env, "/gift-codes");
        Assert.Equal(5, Regex.Matches(p1, "data-giftcode=\"").Count);
        var p3 = await GetHtml(env, "/gift-codes?page=3");
        Assert.Equal(2, Regex.Matches(p3, "data-giftcode=\"").Count);
        var p9 = await GetHtml(env, "/gift-codes?page=9"); // clamps to the last page, 3
        Assert.Equal(2, Regex.Matches(p9, "data-giftcode=\"").Count);
    }

    [Fact]
    public async Task Closed_past_fold_does_not_load_past_codes()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("OLD0001", null);
        var old = await env.Codes.FindAsync("OLD0001");
        await env.Codes.EndAsync(old!.Id);

        var closed = await GetHtml(env, "/gift-codes");
        Assert.Contains("data-giftcodes-past", closed);
        Assert.DoesNotContain("data-giftcode-past=\"OLD0001\"", closed);
        Assert.Contains("href=\"/gift-codes?open=past#gift-past\"", closed);
        Assert.Contains("href=\"/gift-codes?page=2&amp;open=past#gift-past\"", await GetHtml(env, "/gift-codes?page=2"));

        var open = await GetHtml(env, "/gift-codes?open=past");
        Assert.Contains("data-giftcode-past=\"OLD0001\"", open);
        Assert.DoesNotContain("data-giftcode=\"OLD0001\"", open);
    }

    [Fact]
    public async Task A_past_code_says_when_it_was_found_once()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("OLD0002", null);
        var old = await env.Codes.FindAsync("OLD0002");
        await env.Codes.EndAsync(old!.Id);

        var open = await GetHtml(env, "/gift-codes?open=past");
        var row = open[open.IndexOf("data-giftcode-past=\"OLD0002\"", StringComparison.Ordinal)..];
        row = row[..row.IndexOf("</li>", StringComparison.Ordinal)];

        Assert.Single(Regex.Matches(row, "k-giftcode__found"));
    }

    [Fact]
    public async Task Past_fold_is_hidden_when_the_owner_turns_it_off()
    {
        using var env = new GiftCodeEnv();
        await env.Configure(s => s with { GiftCodesShowPast = false });

        var html = await GetHtml(env, "/gift-codes?open=past");

        Assert.DoesNotContain("data-giftcodes-past", html);
    }

    [Fact]
    public async Task Hero_shows_the_active_count_and_the_soonest_expiry()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("LATER01", new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc));
        await env.Codes.AddByOwnerAsync("SOONER1", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        var html = await GetHtml(env, "/gift-codes");

        Assert.Contains("<time data-countdown datetime=\"2026-12-01T00:00:00Z\"", html);
        Assert.Matches("k-stat__value[^>]*><span dir=\"ltr\">2</span>", html);
    }

    [Fact]
    public async Task Hero_says_none_expire_when_no_active_code_has_an_expiry()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("NOEXP02", null);

        var html = await GetHtml(env, "/gift-codes");

        Assert.Matches("k-stat__value[^>]*><span dir=\"ltr\">—</span>", html);
        Assert.Contains("data-giftcodes-none-expire>No expiry announced", html);
        Assert.DoesNotContain("data-countdown", html);
    }

    [Fact]
    public async Task Past_fold_opened_with_no_ended_codes_says_so()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.AddByOwnerAsync("LIVE0001", null);

        var html = await GetHtml(env, "/gift-codes?open=past");

        Assert.Contains("No past codes yet.", html);
        Assert.DoesNotContain("data-giftcode-past=", html);
    }

    // ------------------------------------------------------------------ admin --

    [Fact]
    public async Task Admin_requires_owner()
    {
        using var env = new GiftCodeEnv();
        var anonymous = env.Site.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var res = await anonymous.GetAsync("/admin/gift-codes");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
    }

    [Fact]
    public async Task Owner_adds_and_ends_a_code()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var add = await owner.PostFormAsync(
            "/admin/gift-codes",
            "/admin/gift-codes/codes",
            new() { ["code"] = "HAND01", ["expires"] = "2026-12-01T12:00" }
        );
        Assert.Equal("/admin/gift-codes?done=added", add.Headers.Location!.OriginalString);
        var code = (await env.Codes.FindAsync("HAND01"))!;
        Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), code.ExpiresUtc);
        Assert.Single(env.Published);

        var dup = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/codes", new() { ["code"] = "hand01" });
        Assert.Equal("/admin/gift-codes?error=code-duplicate", dup.Headers.Location!.OriginalString);

        var bad = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/codes", new() { ["code"] = "x" });
        Assert.Equal("/admin/gift-codes?error=code-invalid", bad.Headers.Location!.OriginalString);

        var page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-active-code=\"HAND01\"", page);
        Assert.Contains("href=\"/admin/gift-codes\"", page); // admin nav

        var end = await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/codes/{code.Id}/end", new());
        Assert.Equal("/admin/gift-codes?done=ended", end.Headers.Location!.OriginalString);
        Assert.Empty(await env.Codes.ActiveAsync());
    }

    [Fact]
    public async Task Owner_approves_a_queued_code()
    {
        using var env = new GiftCodeEnv();
        await env.Codes.RecordFoundAsync("QUEUED01", null, "Beebom", null, publish: false);
        await env.Codes.RecordFoundAsync("QUEUED02", null, "Beebom", null, publish: false);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-queued-code=\"QUEUED01\"", page);

        var q1 = (await env.Codes.FindAsync("QUEUED01"))!.Id;
        var q2 = (await env.Codes.FindAsync("QUEUED02"))!.Id;
        Assert.Equal(
            "/admin/gift-codes?done=approved",
            (await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/codes/{q1}/approve", new()))
                .Headers
                .Location!
                .OriginalString
        );
        Assert.Equal(
            "/admin/gift-codes?done=rejected",
            (await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/codes/{q2}/reject", new())).Headers.Location!.OriginalString
        );
        Assert.Equal(
            "/admin/gift-codes?error=missing",
            (await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/codes/{q2}/approve", new()))
                .Headers
                .Location!
                .OriginalString
        );
        Assert.Equal(["QUEUED01"], (await env.Codes.ActiveAsync()).Select(c => c.Code));
    }

    [Fact]
    public async Task Approve_all_queues_real_redemption_tests_and_ends_dead_codes()
    {
        using var env = new RedeemEnv();
        await env.Codes.RecordFoundAsync("GOOD001", RedeemEnv.T0.UtcDateTime.AddHours(1), "source", null, publish: false);
        await env.Codes.RecordFoundAsync("DEAD001", null, "source", null, publish: false);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var unavailable = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/codes/approve-all", new());
        Assert.Equal("/admin/gift-codes?error=test-unavailable#queue", unavailable.Headers.Location!.OriginalString);
        Assert.Equal(2, (await env.Codes.PendingAsync()).Count);

        env.KnowPlayer("123456789");
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync("123456789")).Result);
        var page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-code-approve-all", page);
        var approved = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/codes/approve-all", new());
        Assert.Equal("/admin/gift-codes?done=approved-all#queue", approved.Headers.Location!.OriginalString);
        Assert.Empty(await env.Codes.PendingAsync());
        Assert.Equal(2, await env.Queue.PendingWorkAsync());

        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Success, "SUCCESS"));
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.CodeDead, "CDK NOT FOUND"));
        Assert.Equal(2, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal(GiftCodeStatus.Active, (await env.Codes.FindAsync("GOOD001"))!.Status);
        Assert.Equal(GiftCodeStatus.Ended, (await env.Codes.FindAsync("DEAD001"))!.Status);
        env.Clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(1, await env.Codes.ExpireDueAsync());
        Assert.Equal(GiftCodeStatus.Expired, (await env.Codes.FindAsync("GOOD001"))!.Status);
    }

    [Fact]
    public async Task Owner_manages_sources()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var missingMarker = await owner.PostFormAsync(
            "/admin/gift-codes",
            "/admin/gift-codes/sources",
            new()
            {
                ["name"] = "My site",
                ["url"] = "https://example.com/codes",
                ["kind"] = "section-list",
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, missingMarker.StatusCode);
        Assert.Contains("SourceStart", await missingMarker.Content.ReadAsStringAsync());

        var added = await owner.PostFormAsync(
            "/admin/gift-codes",
            "/admin/gift-codes/sources",
            new()
            {
                ["name"] = "My site",
                ["url"] = "https://example.com/codes",
                ["kind"] = "section-list",
                ["startMarker"] = "Codes",
                ["trusted"] = "true",
            }
        );
        Assert.Equal("/admin/gift-codes?done=source-added", added.Headers.Location!.OriginalString);
        var source = await env.SourceAsync("https://example.com/codes");
        Assert.True(source.Trusted);

        await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/sources/{source.Id}/disable", new());
        await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/sources/{source.Id}/untrust", new());
        source = await env.SourceAsync("https://example.com/codes");
        Assert.False(source.Enabled);
        Assert.False(source.Trusted);

        var removed = await owner.PostFormAsync("/admin/gift-codes", $"/admin/gift-codes/sources/{source.Id}/remove", new());
        Assert.Equal("/admin/gift-codes?done=source-removed", removed.Headers.Location!.OriginalString);
        Assert.DoesNotContain(await env.Sources.AllAsync(), s => s.Url == "https://example.com/codes");
        Assert.Equal(4, (await env.Sources.AllAsync()).Count); // the seeded defaults
    }

    [Fact]
    public async Task Settings_validate_and_save()
    {
        using var env = new GiftCodeEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        Dictionary<string, string> Form(string interval) =>
            new()
            {
                ["checkEnabled"] = "true",
                ["intervalMinutes"] = interval,
                ["newBadgeHours"] = "24",
                ["unavailableRetryHours"] = "12",
                ["fetchTimeoutSeconds"] = "30",
                ["redeemPageUrl"] = "https://ks-giftcode.centurygame.com/",
            };

        var bad = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/settings", Form("2"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"Interval\"", await bad.Content.ReadAsStringAsync());

        var ok = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/settings", Form("30"));
        Assert.Equal("/admin/gift-codes?done=saved", ok.Headers.Location!.OriginalString);
        var s = await env.Get<Kingshot_Utils.Settings.ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (30, 24, 12, 30, false),
            (
                s.GiftCodeCheckIntervalMinutes,
                s.GiftCodeNewBadgeHours,
                s.GiftCodeUnavailableRetryHours,
                s.GiftCodeFetchTimeoutSeconds,
                s.GiftCodeAutoPublishAll
            )
        );
    }

    [Fact]
    public async Task Check_now_writes_a_log_row()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        var owner = await AdminSession.SignedInAsync(env.Site);

        var res = await owner.PostFormAsync("/admin/gift-codes", "/admin/gift-codes/run", new());

        Assert.Equal("/admin/gift-codes?done=checked#runs", res.Headers.Location!.OriginalString);
        var page = await (await owner.GetAsync("/admin/gift-codes")).Content.ReadAsStringAsync();
        Assert.Contains("data-run=", page);
        Assert.Contains("data-source-state=\"ok\"", page);
        Assert.Contains("data-queued-code=\"AKeYD8gK8\"", page);
        Assert.Single(await env.Checks.RecentRunsAsync(5));
    }
}
