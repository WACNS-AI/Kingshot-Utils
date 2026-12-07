using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// The site and security pages post what their markup offers, field for field: each form is read from the rendered page, every
/// control is changed, and the saved settings (or the visible effect) are read back. A renamed or dropped control fails here
/// instead of saving nothing. Destructive buttons sit inside a confirm.
/// </summary>
public class SiteSecurityFormsTests
{
    /// <summary>The password box keeps its required attribute: the browser and a screen reader both tell an empty box from a filled one.</summary>
    private static readonly Regex PasswordRequired = new(@"<input\b[^>]*name=""password""[^>]*\srequired");

    private static string Sorted(params string[] names) => string.Join(",", names.Order(StringComparer.Ordinal));

    private static SiteFactory NewSite(FakeMightPulseClient? fake = null) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake ?? new FakeMightPulseClient()));

    private static async Task<string> PageAsync(AdminSession owner, string url)
    {
        var res = await owner.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadAsStringAsync();
    }

    private static async Task<SiteSettings> SavedAsync(SiteFactory f) =>
        await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    private static Task SaveAsync(SiteFactory f, Func<SiteSettings, SiteSettings> change) =>
        f
            .Services.GetRequiredService<ISiteSettingsService>()
            .GetAsync()
            .ContinueWith(t => f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(change(t.Result)))
            .Unwrap();

    /// <summary>The attributes of the input named <paramref name="name"/> as the page renders it.</summary>
    private static Dictionary<string, string> InputOf(string html, string name)
    {
        var tag = Regex.Match(html, @"<input\b[^>]*\sname=""" + Regex.Escape(name) + @"""[^>]*>").Value;
        Assert.True(tag.Length > 0, $"the page has no input named {name}");
        return Regex
            .Matches(tag, "([\\w:-]+)=\"([^\"]*)\"")
            .GroupBy(m => m.Groups[1].Value)
            .ToDictionary(g => g.Key, g => WebUtility.HtmlDecode(g.First().Groups[2].Value));
    }

    /// <summary>A number the field accepts that is not what it shows now: its minimum, or the next one up when it already shows the minimum.</summary>
    private static string OtherNumber(string html, string name)
    {
        var input = InputOf(html, name);
        var min = int.Parse(input["min"], CultureInfo.InvariantCulture);
        var now =
            input.TryGetValue("value", out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n
                : min - 1;
        return (now == min ? min + 1 : min).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A GET filter as the page offers it: its own fields, then <paramref name="changes"/> on top, as one address.</summary>
    private static string FilterUrl(RenderedForm form, params (string Name, string Value)[] changes)
    {
        Assert.Equal("get", form.Method);
        var fields = form
            .Fields.Where(p => !changes.Any(c => c.Name == p.Key))
            .Select(p => (p.Key, p.Value))
            .Concat(changes.Select(c => (c.Name, c.Value)));
        return form.Action + "?" + string.Join("&", fields.Select(p => $"{Uri.EscapeDataString(p.Item1)}={Uri.EscapeDataString(p.Item2)}"));
    }

    // ---------------------------------------------------------------- settings --

    private static readonly string[] SettingsNumbers =
    [
        "InteractiveDailyReserve",
        "PerIpPermitsPerMinute",
        "UsageCheckSeconds",
        "VisitorFetchSeconds",
        "LiveWaitSeconds",
        "VisitorLaneWorkers",
        "VisitorLaneCapacity",
        "LivePollSeconds",
        "LivePollMaxTries",
        "StatusPollPermitsPerMinute",
        "SuggestionPermitsPerMinute",
        "VisitorLanePerVisitor",
        "PwaNetworkTimeoutMs",
        "PwaMaxStaticEntries",
        "RequestDeadlinePublicSeconds",
        "RequestDeadlineAdminSeconds",
        "RequestDeadlineLongSeconds",
        "GlobalPerIpPermitsPerMinute",
        "ImagePerIpPermitsPerMinute",
        "ImageQueueLimit",
        "ClaimRunWorkers",
        "ClaimRunKeepDays",
        "ClaimPollSeconds",
        "ClaimResultShownMinutes",
        "HistoryCountsCacheSeconds",
        "ListFoldRows",
        "RecallDays",
        "CodesBadgeFreshHours",
        "KvkEntryLiveRows",
        "WelcomeCodesShown",
        "ListPageSize",
        "AdminListPageSize",
        "RosterShowAllMax",
        "SummaryCacheSeconds",
        "SummaryTimeoutSeconds",
        "TrafficMaxWindowDays",
        "AutoRefreshAgeHours",
        "HomeScoresRefreshMinutes",
        "HomeDataRefreshMinutes",
        "RefreshLogRetentionDays",
        "OverviewWindowHours",
        "JobStallMinutes",
        "GiftMoodHours",
        "MoodCacheSeconds",
        "ShareCardCacheMb",
        "ShareCardMaxAgeHours",
        "ShareCardRenderSlots",
    ];

    [Fact]
    public async Task The_settings_form_offers_every_setting_and_saves_each_one()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await PageAsync(owner, "/admin/settings");
        var form = RenderedForm.One(html, "/admin/settings");

        string[] text =
        [
            "HomeKingdomId",
            "HomeAllianceTag",
            "SiteName",
            "LocalizedSiteNames[ar]",
            "Banner",
            "EnabledCultures",
            "DefaultCulture",
            "DefaultTheme",
            "EnabledThemes",
            "EnabledThemesPosted",
            "KvkBattleStages",
            "RecallEnabled",
            "PwaEnabled",
            "PwaPosted",
            "AdminMenuFind",
            "CodesTabBadge",
            "LanguageButton",
            "SubnavStrip",
            "TabbarSearchButton",
        ];
        Assert.Equal(Sorted([.. text, .. SettingsNumbers]), Sorted(form.Offered.ToArray()));

        var changes = SettingsNumbers.ToDictionary(n => n, n => (string?)OtherNumber(html, n));
        changes["SiteName"] = "Test Command";
        changes["LocalizedSiteNames[ar]"] = "قيادة الاختبار";
        changes["Banner"] = "A short banner";
        var res = await form.SubmitAsync(owner, "/admin/settings", changes);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/admin/settings?done=saved", res.Headers.Location!.OriginalString);
        var saved = await SavedAsync(f);
        foreach (var name in SettingsNumbers)
        {
            var property = typeof(SiteSettings).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            Assert.True(property is not null, $"SiteSettings has no {name}");
            Assert.Equal(int.Parse(changes[name]!, CultureInfo.InvariantCulture), (int)property!.GetValue(saved)!);
        }

        Assert.Equal("Test Command", saved.SiteName);
        Assert.Equal("A short banner", saved.Banner);
        Assert.Equal("قيادة الاختبار", saved.LocalizedSiteNames!["ar"]);
    }

    [Fact]
    public async Task Unticking_the_install_switch_turns_the_pwa_off_and_ticking_turns_it_on()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/settings");
        Assert.True((await SavedAsync(f)).PwaEnabled); // on by default

        var off = await form.SubmitAsync(owner, "/admin/settings", RenderedForm.Changes(("PwaEnabled", null)));
        Assert.Equal("/admin/settings?done=saved", off.Headers.Location!.OriginalString);
        Assert.False((await SavedAsync(f)).PwaEnabled);

        var again = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/settings");
        var on = await again.SubmitAsync(owner, "/admin/settings", RenderedForm.Changes(("PwaEnabled", "true")));
        Assert.Equal("/admin/settings?done=saved", on.Headers.Location!.OriginalString);
        Assert.True((await SavedAsync(f)).PwaEnabled);
    }

    [Theory]
    [InlineData("PwaNetworkTimeoutMs", "30001", "PwaNetworkTimeoutMsRange")]
    [InlineData("PwaNetworkTimeoutMs", "-1", "PwaNetworkTimeoutMsRange")]
    [InlineData("PwaMaxStaticEntries", "19", "PwaMaxStaticEntriesRange")]
    [InlineData("PwaMaxStaticEntries", "501", "PwaMaxStaticEntriesRange")]
    public async Task The_install_numbers_refuse_values_out_of_range(string field, string value, string error)
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/settings");

        var res = await form.SubmitAsync(owner, "/admin/settings", RenderedForm.Changes((field, value)));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains($"data-admin-error=\"{error}\"", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_home_alliance_and_language_fields_save_what_they_are_given()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new Kingshot_Utils.MightPulse.Dtos.AllianceDto { Tag = "ABC" });
        using var f = NewSite(fake);
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/settings");

        var res = await form.SubmitAsync(
            owner,
            "/admin/settings",
            RenderedForm.Changes(("HomeKingdomId", "1000"), ("HomeAllianceTag", "ABC"), ("EnabledCultures", "ar, en"), ("DefaultCulture", "ar"))
        );

        Assert.Equal("/admin/settings?done=saved", res.Headers.Location!.OriginalString);
        var saved = await SavedAsync(f);
        Assert.Equal((1000, "ABC", "ar"), (saved.HomeKingdomId, saved.HomeAllianceTag, saved.DefaultCulture));
        Assert.Equal(["ar", "en"], saved.EnabledCultures);
    }

    [Fact]
    public async Task A_bad_number_comes_back_with_its_message_and_saves_nothing()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/settings");
        var before = await SavedAsync(f);

        var res = await form.SubmitAsync(
            owner,
            "/admin/settings",
            RenderedForm.Changes(("InteractiveDailyReserve", "-5"), ("SiteName", "Should not stay"))
        );

        var html = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-admin-error=\"ReserveRange\"", html);
        Assert.Equal(before.SiteName, (await SavedAsync(f)).SiteName);
    }

    [Fact]
    public async Task The_home_feed_form_saves_its_five_fields()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/settings"), "/admin/home-feed");
        Assert.Equal(Sorted("Items", "WatchScan", "MinChangePercent", "CacheMinutes", "ClaimMaxCodes"), Sorted(form.Offered.ToArray()));

        var res = await form.SubmitAsync(
            owner,
            "/admin/settings",
            RenderedForm.Changes(
                ("Items", "4"),
                ("WatchScan", "7"),
                ("MinChangePercent", "7.5"),
                ("CacheMinutes", "11"),
                ("ClaimMaxCodes", "9")
            )
        );

        Assert.Equal("/admin/settings?done=saved", res.Headers.Location!.OriginalString);
        var saved = await SavedAsync(f);
        Assert.Equal(
            (4, 7, 7.5, 11, 9),
            (
                saved.HomeFeedItems,
                saved.HomeFeedWatchScan,
                saved.HomeFeedMinChangePercent,
                saved.HomeFeedCacheMinutes,
                saved.HomeClaimMaxCodes
            )
        );
    }

    // ---------------------------------------------------------------- controls --

    [Fact]
    public async Task The_controls_buttons_act_from_the_rendered_forms()
    {
        var fake = new FakeMightPulseClient();
        using var f = NewSite(fake);
        var owner = await AdminSession.SignedInAsync(f);
        var html = await PageAsync(owner, "/admin/controls");
        Assert.Contains("href=\"/admin/backup\"", html);

        var cached = RenderedForm.One(html, "/admin/cached-only");
        Assert.Equal("true", cached.ValueOf("enabled"));
        await cached.SubmitAsync(owner, "/admin/controls");
        Assert.True((await SavedAsync(f)).CachedOnlyMode);
        // The page now offers the way back.
        var back = RenderedForm.One(await PageAsync(owner, "/admin/controls"), "/admin/cached-only");
        Assert.Equal("false", back.ValueOf("enabled"));
        await back.SubmitAsync(owner, "/admin/controls");
        Assert.False((await SavedAsync(f)).CachedOnlyMode);

        var test = await RenderedForm.One(html, "/admin/test-connection").SubmitAsync(owner, "/admin/controls");
        Assert.Equal(HttpStatusCode.Redirect, test.StatusCode);
        Assert.Contains("data-connection=", await PageAsync(owner, test.Headers.Location!.OriginalString));

        var cache = f.Services.GetRequiredService<MightPulseCache>();
        cache.Set(
            "k",
            new MightPulseResult<Kingshot_Utils.MightPulse.Dtos.UsageDto>(
                MightPulseStatus.Ok,
                new Kingshot_Utils.MightPulse.Dtos.UsageDto()
            )
        );
        await RenderedForm.One(html, "/admin/cache/clear").SubmitAsync(owner, "/admin/controls");
        Assert.Equal(0, cache.Count);
    }

    // ---------------------------------------------------------------- password --

    [Fact]
    public async Task The_password_form_changes_the_password_and_refuses_a_wrong_current_one()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var form = RenderedForm.One(await PageAsync(owner, "/admin/password"), "/admin/password");
        Assert.Equal(Sorted("current", "next"), Sorted(form.Offered.ToArray()));

        var wrong = await form.SubmitAsync(
            owner,
            "/admin/password",
            RenderedForm.Changes(("current", "not-it"), ("next", "a-brand-new-password"))
        );
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("data-admin-error=\"PasswordChangeFailed\"", await wrong.Content.ReadAsStringAsync());

        var ok = await form.SubmitAsync(
            owner,
            "/admin/password",
            RenderedForm.Changes(("current", AdminSession.OwnerPassword), ("next", "a-brand-new-password"))
        );
        Assert.Equal("/admin/password?done=password", ok.Headers.Location!.OriginalString);
        var fresh = new AdminSession(f);
        Assert.Equal(HttpStatusCode.Redirect, (await fresh.LoginAsync("a-brand-new-password")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await new AdminSession(f).LoginAsync(AdminSession.OwnerPassword)).StatusCode);
    }

    [Fact]
    public async Task The_login_form_takes_the_password_and_keeps_the_return_address()
    {
        using var f = NewSite();
        var guest = new AdminSession(f);
        var login = RenderedForm.One(await PageAsync(guest, "/admin/login"), "/admin/login");
        Assert.Equal(Sorted("password", "returnUrl"), Sorted(login.Offered.ToArray()));
        Assert.Matches(PasswordRequired, await PageAsync(guest, "/admin/login"));
        var bad = await login.SubmitAsync(guest, "/admin/login", RenderedForm.Changes(("password", "nope")));
        Assert.Contains("data-login-error", await bad.Content.ReadAsStringAsync());
        var good = await login.SubmitAsync(guest, "/admin/login", RenderedForm.Changes(("password", AdminSession.OwnerPassword)));
        Assert.Equal(HttpStatusCode.Redirect, good.StatusCode);
    }

    [Fact]
    public async Task The_claim_form_takes_the_password_of_a_signed_in_account()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(NewSite());
        var user = await UserSession.SignedInAsync(f, new ExternalIdentity("Google", "claimer", "Claimer", "claimer@example.test", true, null));
        var html = await (await user.GetAsync("/admin/claim")).Content.ReadAsStringAsync();
        var claim = RenderedForm.One(html, "/admin/claim");
        Assert.Equal(Sorted("password"), Sorted(claim.Offered.ToArray()));
        Assert.Matches(PasswordRequired, html);

        var wrong = await user.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = "nope" });
        Assert.Contains("data-login-error", await wrong.Content.ReadAsStringAsync());
        var good = await user.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });
        Assert.Equal(HttpStatusCode.Redirect, good.StatusCode);
        Assert.Equal("/admin", good.Headers.Location!.OriginalString);
    }

    // ---------------------------------------------------------------- traffic --

    private static async Task SeedTrafficAsync(SiteFactory f, int count)
    {
        var writer = f.Services.GetRequiredService<RequestLogWriter>();
        await writer.FlushAsync();
        var now = DateTime.UtcNow;
        for (var i = 0; i < count; i++)
            writer.TryWrite(
                new RequestLogEntry(
                    now.AddSeconds(-i - 1),
                    "GET",
                    $"/page/{i % 3}",
                    null,
                    200,
                    5,
                    $"203.0.113.{i % 5}",
                    null,
                    null,
                    null,
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0.0.0 Safari/537.36",
                    "desktop",
                    "Windows",
                    "Chrome",
                    false,
                    false,
                    null,
                    false,
                    null
                )
            );
        await writer.FlushAsync();
    }

    [Fact]
    public async Task The_traffic_filter_narrows_the_rows_and_the_settings_form_saves_every_field()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        await SeedTrafficAsync(f, 9);
        var html = await PageAsync(owner, "/admin/traffic");

        var filter = RenderedForm.One(html, "/admin/traffic");
        Assert.Equal(
            Sorted("range", "from", "to", "ip", "path", "status", "country", "user", "bot", "method", "static"),
            Sorted(filter.Offered.ToArray())
        );
        var narrowed = await PageAsync(owner, FilterUrl(filter, ("path", "/page/1"), ("range", "24h")));
        Assert.Contains("data-traffic-total=\"3\"", narrowed);
        Assert.Contains("name=\"path\"", narrowed);
        // 9 rows from 5 addresses (i % 5): address .1 holds two; nothing was a 404 or a POST.
        Assert.Contains("data-traffic-total=\"2\"", await PageAsync(owner, FilterUrl(filter, ("ip", "203.0.113.1"), ("path", "/page/"))));
        Assert.Contains("data-traffic-empty", await PageAsync(owner, FilterUrl(filter, ("status", "404"), ("path", "/page/"))));
        Assert.Contains("data-traffic-empty", await PageAsync(owner, FilterUrl(filter, ("method", "POST"), ("path", "/page/"))));
        Assert.Contains("data-traffic-total=\"9\"", await PageAsync(owner, FilterUrl(filter, ("method", "GET"), ("status", "200"), ("path", "/page/"))));

        var form = RenderedForm.One(html, "/admin/traffic/settings");
        Assert.Equal(
            Sorted(
                "enabled",
                "staticFiles",
                "bots",
                "owner",
                "queryStrings",
                "retentionDays",
                "routeLatencyRows",
                "routeLatencyMinSamples"
            ),
            Sorted(form.Offered.ToArray())
        );
        var res = await form.SubmitAsync(
            owner,
            "/admin/traffic",
            RenderedForm.Changes(
                ("enabled", null),
                ("staticFiles", null),
                ("bots", null),
                ("owner", null),
                ("queryStrings", null),
                ("retentionDays", "12"),
                ("routeLatencyRows", "30"),
                ("routeLatencyMinSamples", "7")
            )
        );

        Assert.Equal("/admin/traffic?done=saved", res.Headers.Location!.OriginalString);
        var s = await SavedAsync(f);
        Assert.False(s.RequestLogEnabled || s.RequestLogStaticFiles || s.RequestLogBots || s.RequestLogOwner || s.RequestLogQueryStrings);
        Assert.Equal((12, 30, 7), (s.RequestLogRetentionDays, s.RouteLatencyRows, s.RouteLatencyMinSamples));

        // Ticked again, the boxes come back on.
        var again = RenderedForm.One(await PageAsync(owner, "/admin/traffic"), "/admin/traffic/settings");
        await again.SubmitAsync(
            owner,
            "/admin/traffic",
            RenderedForm.Changes(
                ("enabled", "true"),
                ("staticFiles", "true"),
                ("bots", "true"),
                ("owner", "true"),
                ("queryStrings", "true")
            )
        );
        s = await SavedAsync(f);
        Assert.True(s.RequestLogEnabled && s.RequestLogStaticFiles && s.RequestLogBots && s.RequestLogOwner && s.RequestLogQueryStrings);
    }

    // ---------------------------------------------------------------- blocking --

    [Fact]
    public async Task Blocking_adds_a_network_removes_it_after_asking_and_saves_the_message()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await PageAsync(owner, "/admin/blocking");

        var add = RenderedForm.One(html, "/admin/blocking/add");
        Assert.Equal(Sorted("network", "reason", "expires"), Sorted(add.Offered.ToArray()));
        var added = await add.SubmitAsync(
            owner,
            "/admin/blocking",
            RenderedForm.Changes(("network", "198.51.100.0/24"), ("reason", "Test block"))
        );
        Assert.Equal("/admin/blocking?done=added", added.Headers.Location!.OriginalString);

        html = await PageAsync(owner, "/admin/blocking");
        Assert.Contains("data-block=\"198.51.100.0/24\"", html);
        Assert.Contains("Test block", html);
        var id = Regex.Match(html, @"/admin/blocking/(\d+)/remove").Groups[1].Value;
        var remove = RenderedForm.One(html, $"/admin/blocking/{id}/remove");
        Assert.True(remove.InsideConfirm, "removing a block asks first");
        var removed = await remove.SubmitAsync(owner, "/admin/blocking");
        Assert.Equal("/admin/blocking?done=removed", removed.Headers.Location!.OriginalString);
        Assert.Contains("data-blocks-empty", await PageAsync(owner, "/admin/blocking"));

        var message = RenderedForm.One(html, "/admin/blocking/message");
        Assert.Equal(Sorted("message"), Sorted(message.Offered.ToArray()));
        await message.SubmitAsync(owner, "/admin/blocking", RenderedForm.Changes(("message", "Blocked for testing")));
        Assert.Equal("Blocked for testing", (await SavedAsync(f)).IpBlockMessage);
    }

    [Fact]
    public async Task Lifting_a_ban_asks_first_and_clears_it()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO users (display_name, security_stamp, banned_utc, created_utc) VALUES ('Banned Visitor', 'stamp', UTC_TIMESTAMP(), UTC_TIMESTAMP())"
        );
        var userId = await db.ExecuteScalarAsync<long>("SELECT id FROM users WHERE display_name = 'Banned Visitor'");

        var html = await PageAsync(owner, "/admin/blocking");
        Assert.Contains($"data-banned-user=\"{userId}\"", html);
        var unban = RenderedForm.One(html, $"/admin/users/{userId}/ban");
        Assert.True(unban.InsideConfirm, "lifting a ban asks first");
        Assert.Equal("false", unban.ValueOf("banned"));
        await unban.SubmitAsync(owner, "/admin/blocking");
        Assert.Contains("data-banned-empty", await PageAsync(owner, "/admin/blocking"));
    }

    // ---------------------------------------------------------------- audit, errors, logs, site log --

    [Fact]
    public async Task The_audit_filter_finds_rows_and_the_retention_form_saves()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        var html = await PageAsync(owner, "/admin/audit");
        var filter = RenderedForm.One(html, "/admin/audit");
        Assert.Equal(Sorted("action", "actor", "ip", "from", "to"), Sorted(filter.Offered.ToArray()));

        Assert.DoesNotContain("data-audit-empty", await PageAsync(owner, FilterUrl(filter, ("action", "auth.admin.login"))));
        Assert.Contains("data-audit-empty", await PageAsync(owner, FilterUrl(filter, ("action", "no.such.action"))));

        var retention = RenderedForm.One(html, "/admin/audit/settings");
        Assert.Equal(Sorted("retentionDays"), Sorted(retention.Offered.ToArray()));
        var res = await retention.SubmitAsync(owner, "/admin/audit", RenderedForm.Changes(("retentionDays", "45")));
        Assert.Equal("/admin/audit?done=saved", res.Headers.Location!.OriginalString);
        Assert.Equal(45, (await SavedAsync(f)).AuditLogRetentionDays);
    }

    [Fact]
    public async Task The_audit_pager_keeps_the_filter_it_was_opened_with()
    {
        using var f = NewSite();
        var owner = await AdminSession.SignedInAsync(f);
        for (var i = 0; i < 52; i++)
            await owner.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = i % 2 == 0 ? "true" : "false" });

        var first = await PageAsync(owner, "/admin/audit?action=admin.cached-only");
        Assert.Contains("data-audit-total=\"52\"", first);
        var next = WebUtility.HtmlDecode(Regex.Match(first, "href=\"([^\"]*before=[^\"]*)\"").Groups[1].Value);
        Assert.Contains("action=admin.cached-only", next);

        var second = await PageAsync(owner, next);
        Assert.Contains("data-audit-total=\"52\"", second);
        Assert.Equal(2, Regex.Matches(second, "data-audit-action=\"admin.cached-only\"").Count);
    }

    [Fact]
    public async Task The_errors_and_logs_pages_filter_and_save_their_settings()
    {
        await using var site = await SeededSite.CreateAsync();
        var owner = await site.OwnerAsync();
        var f = site.Factory;

        var errors = await PageAsync(owner, "/admin/errors");
        var filter = RenderedForm.One(errors, "/admin/errors");
        Assert.Equal(Sorted("ref", "q"), Sorted(filter.Offered.ToArray()));
        var found = await PageAsync(owner, FilterUrl(filter, ("ref", SeededSite.TraceId[..8])));
        Assert.Contains($"data-error-id=\"{site.ErrorId}\"", found);
        Assert.Contains("data-errors-empty", await PageAsync(owner, FilterUrl(filter, ("q", "no-error-says-this"))));
        var errorRetention = RenderedForm.One(errors, "/admin/errors/settings");
        Assert.Equal(Sorted("retentionDays"), Sorted(errorRetention.Offered.ToArray()));
        await errorRetention.SubmitAsync(owner, "/admin/errors", RenderedForm.Changes(("retentionDays", "21")));
        Assert.Equal(21, (await SavedAsync(f)).ErrorLogRetentionDays);

        var logs = await PageAsync(owner, "/admin/logs");
        var logFilter = RenderedForm.One(logs, "/admin/logs");
        Assert.Equal(Sorted("level", "category", "ref", "q"), Sorted(logFilter.Offered.ToArray()));
        Assert.Contains("data-logs-total=", await PageAsync(owner, FilterUrl(logFilter, ("level", "Error"))));
        var logSettings = RenderedForm.One(logs, "/admin/logs/settings");
        Assert.Equal(Sorted("retentionDays", "level"), Sorted(logSettings.Offered.ToArray()));
        await logSettings.SubmitAsync(owner, "/admin/logs", RenderedForm.Changes(("retentionDays", "9"), ("level", "Error")));
        var saved = await SavedAsync(f);
        Assert.Equal((9, "Error"), (saved.AppLogRetentionDays, saved.AppLogMinLevel));
    }

    [Fact]
    public async Task The_site_log_filter_and_settings_form_work_from_the_markup()
    {
        await using var site = await SeededSite.CreateAsync();
        var owner = await site.OwnerAsync();

        var html = await PageAsync(owner, "/admin/site-log");
        var filter = RenderedForm.One(html, "/admin/site-log");
        Assert.Equal(Sorted("outcome", "code", "step", "source", "q", "ref", "failed"), Sorted(filter.Offered.ToArray()));
        Assert.Contains(
            $"data-sitelog-id=\"{site.SiteLogId}\"",
            await PageAsync(owner, FilterUrl(filter, ("ref", SeededSite.TraceId[..8])))
        );
        Assert.Contains("data-sitelog-empty", await PageAsync(owner, FilterUrl(filter, ("q", "no-request-has-this"))));

        var form = RenderedForm.One(html, "/admin/site-log/settings");
        Assert.Equal(Sorted("enabled", "retentionDays", "bodyChars"), Sorted(form.Offered.ToArray()));
        var res = await form.SubmitAsync(
            owner,
            "/admin/site-log",
            RenderedForm.Changes(("enabled", null), ("retentionDays", "5"), ("bodyChars", "300"))
        );
        Assert.Equal("/admin/site-log?done=saved", res.Headers.Location!.OriginalString);
        var s = await SavedAsync(site.Factory);
        Assert.False(s.SiteRequestLogEnabled);
        Assert.Equal((5, 300), (s.SiteRequestLogRetentionDays, s.SiteRequestLogBodyChars));
    }

    // ---------------------------------------------------------------- overview jobs --

    [Fact]
    public async Task The_job_buttons_pause_after_asking_and_resume_in_one_press()
    {
        using var f = NewSite();
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM job_status");
        await SaveAsync(f, s => s with { CrawlerEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);

        var pause = RenderedForm.One(await PageAsync(owner, "/admin"), "/admin/jobs/crawler/pause");
        Assert.True(pause.InsideConfirm, "pausing a job asks first");
        await pause.SubmitAsync(owner, "/admin");
        Assert.False((await SavedAsync(f)).CrawlerEnabled);

        var html = await PageAsync(owner, "/admin");
        var resume = RenderedForm.One(html, "/admin/jobs/crawler/resume");
        Assert.False(resume.InsideConfirm, "resuming stays one press");
        await resume.SubmitAsync(owner, "/admin");
        Assert.True((await SavedAsync(f)).CrawlerEnabled);
    }

    [Fact]
    public async Task Turning_the_crawler_on_asks_first_and_then_switches_it_on()
    {
        using var f = NewSite();
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM job_status");
        await SaveAsync(f, s => s with { CrawlerEnabled = false });
        // A run that finds the crawler off is what makes the panel say "Off" and offer to turn it on.
        await f.Services.GetRequiredService<Kingshot_Utils.Crawler.CrawlerJob>().RunOnceAsync(DateTimeOffset.UtcNow, default);
        var owner = await AdminSession.SignedInAsync(f);

        var html = await PageAsync(owner, "/admin");
        var turnOn = RenderedForm.With(html, "/admin/jobs/crawler/resume").Single();
        Assert.True(turnOn.InsideConfirm, "turning the crawler on spends API quota, so it asks first");
        await turnOn.SubmitAsync(owner, "/admin");

        Assert.True((await SavedAsync(f)).CrawlerEnabled);
    }
}
