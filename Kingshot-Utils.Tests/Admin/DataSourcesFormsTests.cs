using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.AdminData;
using Kingshot_Utils.Features.AdminData.Controllers;
using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// The owner's data-source pages (API accounts, keys, usage, crawler, stored data, start from zero, history): every form is
/// read from the rendered page, posted the way a browser would with real values, and the saved result is checked. A renamed
/// or dropped field would save nothing, and these tests fail on it. The field names are pinned too, so the markup can change
/// but not what it posts. Destructive forms are pinned inside a confirm.
/// </summary>
public class DataSourcesFormsTests
{
    private const string Token = "__RequestVerificationToken";
    private const string Secret = "kss_abcdef1234567890WXYZ";

    private sealed class OkTester : IApiKeyTester
    {
        public Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(new ApiKeyCheck(MightPulseStatus.Ok, true));
    }

    private static SiteFactory Site() =>
        new SiteFactory().WithConfig("MightPulse:ApiKey", "").ConfigureTestServices(s => s.AddSingleton<IApiKeyTester, OkTester>());

    private static async Task<string> PageAsync(AdminSession owner, string url) =>
        await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

    private static string Loc(HttpResponseMessage res) => res.Headers.Location!.OriginalString;

    private static Task<SiteSettings> SettingsAsync(SiteFactory f) => f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();

    // ---- API accounts ----

    [Fact]
    public async Task Accounts_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<ApiKeyAccountStore>();
        const string url = "/admin/api-accounts";

        var html = await PageAsync(owner, url);
        var add = RenderedForm.One(html, "/admin/api-accounts/add");
        Assert.Equal([Token, "name"], add.Names);
        var added = await add.SubmitAsync(owner, url, new Dictionary<string, string?> { ["name"] = "Second Discord" });
        Assert.StartsWith("/admin/api-accounts", Loc(added));
        var account = Assert.Single((await store.ListAsync()).Where(a => a.Name == "Second Discord"));

        html = await PageAsync(owner, url);
        var rename = RenderedForm.One(html, $"/admin/api-accounts/{account.Id}/rename");
        Assert.Equal([Token, "name"], rename.Names);
        Assert.Equal("Second Discord", rename.ValueOf("name"));
        await rename.SubmitAsync(owner, url, new Dictionary<string, string?> { ["name"] = "Other Discord" });
        Assert.Equal("Other Discord", Assert.Single((await store.ListAsync()).Where(a => a.Id == account.Id)).Name);

        // The default account and any account that holds keys have no delete form.
        var defaultId = (await store.ListAsync()).Single(a => a.GroupKey == "default").Id;
        Assert.Empty(RenderedForm.With(html, $"/admin/api-accounts/{defaultId}/delete"));

        var delete = RenderedForm.One(await PageAsync(owner, url), $"/admin/api-accounts/{account.Id}/delete");
        Assert.Equal([Token], delete.Names);
        Assert.True(delete.InsideConfirm, "deleting an account must ask first");
        await delete.SubmitAsync(owner, url);
        Assert.DoesNotContain(await store.ListAsync(), a => a.Id == account.Id);
    }

    // ---- Keys ----

    [Fact]
    public async Task Keys_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        var keys = f.Services.GetRequiredService<ApiKeyStore>();
        var accounts = f.Services.GetRequiredService<ApiKeyAccountStore>();
        var second = await accounts.CreateAsync("Second account");
        const string url = "/admin/keys";

        var html = await PageAsync(owner, url);
        var add = RenderedForm.One(html, "/admin/keys/add");
        Assert.Equal([Token, "accountId", "key", "label"], add.Names);
        Assert.Equal("", add.ValueOf("key"));
        var added = await add.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["label"] = "main",
                ["key"] = Secret,
                ["accountId"] = second.ToString(),
            }
        );
        Assert.Equal("/admin/keys?done=added", Loc(added));
        var key = Assert.Single(await keys.ListAsync());
        Assert.Equal("main", key.Label);
        Assert.Equal(await accounts.GroupKeyAsync(second), key.AccountGroup);

        html = await PageAsync(owner, url);
        Assert.DoesNotContain(Secret, html);
        var pageCheck = RenderedForm.One(html, "/admin/keys/check");
        Assert.Equal([Token], pageCheck.Names);
        Assert.Equal("/admin/keys?done=checking", Loc(await pageCheck.SubmitAsync(owner, url)));
        var account = RenderedForm.One(html, $"/admin/keys/{key.Id}/account");
        Assert.Equal([Token, "accountId"], account.Names);
        Assert.Equal(second.ToString(), account.ValueOf("accountId"));
        var defaultId = (await accounts.ListAsync()).Single(a => a.GroupKey == "default").Id;
        Assert.Equal(
            "/admin/keys?done=group-saved",
            Loc(await account.SubmitAsync(owner, url, new Dictionary<string, string?> { ["accountId"] = defaultId.ToString() }))
        );
        Assert.Equal("default", Assert.Single(await keys.ListAsync()).AccountGroup);

        // The one toggle form flips the key: it offers "off" while on, then "on".
        var toggle = RenderedForm.One(await PageAsync(owner, url), $"/admin/keys/{key.Id}/enabled");
        Assert.Equal([Token, "enabled"], toggle.Names);
        Assert.Equal("false", toggle.ValueOf("enabled"));
        Assert.Equal("/admin/keys?done=disabled", Loc(await toggle.SubmitAsync(owner, url)));
        Assert.False(Assert.Single(await keys.ListAsync()).Enabled);
        toggle = RenderedForm.One(await PageAsync(owner, url), $"/admin/keys/{key.Id}/enabled");
        Assert.Equal("true", toggle.ValueOf("enabled"));
        Assert.Equal("/admin/keys?done=enabled", Loc(await toggle.SubmitAsync(owner, url)));
        Assert.True(Assert.Single(await keys.ListAsync()).Enabled);

        var check = RenderedForm.One(await PageAsync(owner, url), $"/admin/keys/{key.Id}/check");
        Assert.Equal([Token], check.Names);
        Assert.Equal("/admin/keys?done=checked", Loc(await check.SubmitAsync(owner, url)));
        Assert.Equal(true, Assert.Single(await keys.ListAsync()).Mighty);

        var delete = RenderedForm.One(await PageAsync(owner, url), $"/admin/keys/{key.Id}/delete");
        Assert.Equal([Token], delete.Names);
        Assert.True(delete.InsideConfirm, "deleting a key must ask first");
        Assert.Equal("/admin/keys?done=deleted", Loc(await delete.SubmitAsync(owner, url)));
        Assert.Empty(await keys.ListAsync());
    }

    // ---- Usage ----

    private static readonly string[] UsageNames =
    [
        Token,
        "ApiCallLogRetentionDays",
        "AutoRefreshAgeHours",
        "AutoRefreshBatchSeconds",
        "BackgroundMaxAgeMinutes",
        "BackgroundMaxCallsPerDay",
        "BotsMayFetchLive",
        "BotsTriggerRefresh",
        "HomeDataRefreshMinutes",
        "HomeScoresIdleMinutes",
        "HomeScoresRefreshMinutes",
        "InteractiveDailyReserve",
        "KvkGraceMinutes",
        "MightPulseApiEnabled",
        "RefreshButtonMaxAgeSeconds",
        "RefreshHotMinutes",
        "RefreshHotViews",
        "RefreshOnView",
        "RefreshWarmDays",
        "RefreshWarmHours",
        "SavedCopyFallback",
        "SavedCopyMaxAgeDays",
        "SiteSourceAlliances",
        "SiteSourceBaseUrl",
        "SiteSourceEnabled",
        "SiteSourceKvkScores",
        "SiteSourceMaxAgeMinutes",
        "SiteSourceMaxWaitSeconds",
        "SiteSourcePerMinute",
        "SiteSourcePlayers",
        "SiteSourceRespectRobots",
        "SiteSourceTimeoutSeconds",
    ];

    [Fact]
    public async Task Usage_settings_form_keeps_every_field_and_saves_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/usage";

        var html = await PageAsync(owner, url);
        var range = RenderedForm.One(html, "/admin/usage");
        Assert.Equal("get", range.Method);
        Assert.Equal(["range"], range.Names);
        var pageCheck = RenderedForm.One(html, "/admin/usage/check");
        Assert.Equal([Token], pageCheck.Names);
        Assert.StartsWith("/admin/usage", Loc(await pageCheck.SubmitAsync(owner, url)));

        // The range form is a GET: the chosen period comes back selected, and the rendered default is another one.
        var chosen = AdminUsageController.RangeOptions.Last();
        Assert.NotEqual(chosen, range.ValueOf("range"));
        var filtered = await PageAsync(owner, $"/admin/usage?range={chosen}");
        Assert.Contains($"<option value=\"{chosen}\" selected=\"selected\">", filtered);

        var form = RenderedForm.One(html, "/admin/usage/settings");
        Assert.Equal(UsageNames.Order(StringComparer.Ordinal).ToArray(), form.Names);

        // As rendered it posts as it is, and the rendered values are the stored ones.
        var before = await SettingsAsync(f);
        Assert.Equal("/admin/usage?done=saved", Loc(await form.SubmitAsync(owner, url)));
        Assert.Equal(before.BackgroundMaxCallsPerDay, (await SettingsAsync(f)).BackgroundMaxCallsPerDay);

        var changed = await form.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["BackgroundMaxCallsPerDay"] = "1234",
                ["InteractiveDailyReserve"] = "77",
                ["RefreshHotViews"] = "9",
                ["ApiCallLogRetentionDays"] = "12",
                ["SiteSourceBaseUrl"] = "https://example.test/base",
                ["SiteSourcePerMinute"] = "5",
                ["SiteSourcePlayers"] = "true",
                ["SiteSourceAlliances"] = null,
                ["SiteSourceKvkScores"] = null,
                ["RefreshOnView"] = null,
                ["BotsMayFetchLive"] = "true",
                ["MightPulseApiEnabled"] = null,
            }
        );
        Assert.Equal("/admin/usage?done=saved", Loc(changed));
        var s = await SettingsAsync(f);
        Assert.Equal(1234, s.BackgroundMaxCallsPerDay);
        Assert.Equal(77, s.InteractiveDailyReserve);
        Assert.Equal(9, s.RefreshHotViews);
        Assert.Equal(12, s.ApiCallLogRetentionDays);
        Assert.Equal("https://example.test/base", s.SiteSourceBaseUrl);
        Assert.Equal(5, s.SiteSourcePerMinute);
        Assert.Equal(["player"], s.SiteSourceKinds.Select(k => k.ToLowerInvariant()).Where(k => k == "player").ToArray());
        Assert.False(s.RefreshOnView);
        Assert.True(s.BotsMayFetchLive);
        Assert.False(s.MightPulseApiEnabled);

        // A bad number shows the page again with the typed values and the field marked.
        var bad = await form.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?> { ["RefreshButtonMaxAgeSeconds"] = "5", ["BackgroundMaxCallsPerDay"] = "4321" }
        );
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var badHtml = await bad.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-errors=\"RefreshButtonMaxAgeSeconds\"", badHtml);
        Assert.Equal("4321", RenderedForm.One(badHtml, "/admin/usage/settings").ValueOf("BackgroundMaxCallsPerDay"));
        Assert.Equal(1234, (await SettingsAsync(f)).BackgroundMaxCallsPerDay);
    }

    // ---- Crawler ----

    private static readonly string[] CrawlerNames =
    [
        Token,
        "alliancesPerKingdom",
        "autoScale",
        "enabled",
        "followUp",
        "intervalHours",
        "kingdomPageSize",
        "kingdoms",
        "keySharePercent",
        "maxCallsPerDay",
        "maxCallsPerMinute",
        "membersFull",
        "parallelPerKey",
        "parallelism",
        "playerDetails",
        "priorityAfterFetchHours",
        "priorityAfterOverdueHours",
        "refreshStored",
        "retryMinutes",
        "scope",
        "searchMaxResults",
        "searchMinChars",
        "searchRebuildWorkers",
        "searchSuggestResults",
        "tickSeconds",
        "topPlayers",
        "unaffiliated",
        "visitorReserve",
        "waitSeconds",
    ];

    [Fact]
    public async Task Crawler_settings_form_keeps_every_field_and_saves_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/crawler";

        var html = await PageAsync(owner, url);
        var form = RenderedForm.One(html, "/admin/crawler/settings");
        Assert.Equal(CrawlerNames.Order(StringComparer.Ordinal).ToArray(), form.Names);
        Assert.Equal("/admin/crawler?done=saved", Loc(await form.SubmitAsync(owner, url)));

        var changed = await form.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["scope"] = "List",
                ["kingdoms"] = "2585, 1241",
                ["intervalHours"] = "12",
                ["priorityAfterFetchHours"] = "5",
                ["priorityAfterOverdueHours"] = "30",
                ["maxCallsPerDay"] = "5000",
                ["maxCallsPerMinute"] = "20",
                ["tickSeconds"] = "30",
                ["parallelism"] = "2",
                ["parallelPerKey"] = "2",
                ["keySharePercent"] = "40",
                ["retryMinutes"] = "9",
                ["visitorReserve"] = "250",
                ["waitSeconds"] = "7",
                ["alliancesPerKingdom"] = "11",
                ["kingdomPageSize"] = "50",
                ["searchMinChars"] = "3",
                ["searchMaxResults"] = "60",
                ["searchSuggestResults"] = "6",
                ["searchRebuildWorkers"] = "2",
                ["enabled"] = null,
                ["autoScale"] = "true",
                ["topPlayers"] = "true",
                ["playerDetails"] = null,
                ["membersFull"] = "true",
                ["unaffiliated"] = "true",
                ["refreshStored"] = "true",
                ["followUp"] = null,
            }
        );
        Assert.Equal("/admin/crawler?done=saved", Loc(changed));
        var s = await SettingsAsync(f);
        Assert.Equal(CrawlerScope.List, s.CrawlerScope);
        Assert.Equal([2585, 1241], s.CrawlerKingdoms);
        Assert.Equal(12, s.CrawlerIntervalHours);
        Assert.Equal(5, s.CrawlerPriorityAfterFetchHours);
        Assert.Equal(30, s.CrawlerPriorityAfterOverdueHours);
        Assert.Equal(5000, s.CrawlerMaxCallsPerDay);
        Assert.Equal(20, s.CrawlerMaxCallsPerMinute);
        Assert.Equal(30, s.CrawlerTickSeconds);
        Assert.Equal(40, s.CrawlerKeySharePercent);
        Assert.Equal(9, s.CrawlerRetryMinutes);
        Assert.Equal(250, s.InteractiveDailyReserve);
        Assert.Equal(7, s.CrawlerWaitSeconds);
        Assert.Equal(11, s.CrawlerAlliancesPerKingdom);
        Assert.Equal(50, s.CrawlerKingdomPageSize);
        Assert.Equal(3, s.SearchMinChars);
        Assert.Equal(60, s.SearchMaxResults);
        Assert.Equal(6, s.SearchSuggestResults);
        Assert.Equal(2, s.SearchRebuildWorkers);
        Assert.False(s.CrawlerEnabled);
        Assert.True(s.CrawlerAutoScale);
        Assert.True(s.CrawlerTopPlayers);
        Assert.False(s.CrawlerPlayerDetails);
        Assert.True(s.CrawlerAllianceMembersFull);
        Assert.True(s.CrawlerUnaffiliatedPlayers);
        Assert.True(s.CrawlerRefreshStored);
        Assert.False(s.CrawlerFollowUp);

        // The saved values come back in the rendered form.
        var again = RenderedForm.One(await PageAsync(owner, url), "/admin/crawler/settings");
        Assert.Equal("List", again.ValueOf("scope"));
        Assert.Equal("2585, 1241", again.ValueOf("kingdoms"));
        Assert.Equal("5000", again.ValueOf("maxCallsPerDay"));
        Assert.Null(again.ValueOf("enabled"));
        Assert.Equal("true", again.ValueOf("autoScale"));

        // A bad number shows the page again, names the field, keeps what was typed.
        var bad = await again.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?> { ["tickSeconds"] = "1", ["maxCallsPerDay"] = "777" }
        );
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var badHtml = await bad.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-errors=\"Tick\"", badHtml);
        Assert.Equal("777", RenderedForm.One(badHtml, "/admin/crawler/settings").ValueOf("maxCallsPerDay"));
        Assert.Equal(5000, (await SettingsAsync(f)).CrawlerMaxCallsPerDay);
    }

    [Fact]
    public async Task Crawler_action_forms_post_and_the_destructive_one_asks_first()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/crawler";
        var html = await PageAsync(owner, url);

        foreach (var action in new[] { "run", "reseed", "clear", "rebuild-search" })
            Assert.Equal([Token], RenderedForm.One(html, $"/admin/crawler/{action}").Names);
        Assert.True(RenderedForm.One(html, "/admin/crawler/clear").InsideConfirm, "clearing the queue must ask first");

        Assert.Equal("/admin/crawler?done=run", Loc(await RenderedForm.One(html, "/admin/crawler/run").SubmitAsync(owner, url)));
        Assert.Equal("/admin/crawler?done=cleared", Loc(await RenderedForm.One(html, "/admin/crawler/clear").SubmitAsync(owner, url)));
        Assert.Equal("/admin/crawler?done=reseed", Loc(await RenderedForm.One(html, "/admin/crawler/reseed").SubmitAsync(owner, url)));

        // The rebuild hooks the page script reads are on the page while idle (the stop form shows only while it runs).
        Assert.Contains("data-rebuild-status=\"idle\"", html);
        Assert.Contains("data-rebuild-url=\"/admin/crawler/rebuild-status\"", html);
        Assert.Empty(RenderedForm.With(html, "/admin/crawler/rebuild-search/stop"));
    }

    // ---- Data ----

    [Fact]
    public async Task Data_page_forms_keep_their_fields_and_save_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        const string url = "/admin/data";

        var html = await PageAsync(owner, url);
        var images = RenderedForm.One(html, "/admin/data/images");
        Assert.Equal([Token, "hosts", "maxKilobytes", "refreshDays"], images.Names);
        var saved = await images.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["hosts"] = "img.example.test\ncdn.example.org",
                ["maxKilobytes"] = "512",
                ["refreshDays"] = "14",
            }
        );
        Assert.Equal("/admin/data?done=images-saved", Loc(saved));
        var s = await SettingsAsync(f);
        Assert.Equal(["img.example.test", "cdn.example.org"], s.ImageSourceHosts);
        Assert.Equal(512, s.ImageMaxKilobytes);
        Assert.Equal(14, s.ImageRefreshDays);

        var again = RenderedForm.One(await PageAsync(owner, url), "/admin/data/images");
        Assert.Equal("img.example.test\ncdn.example.org", again.ValueOf("hosts")?.Replace("\r\n", "\n"));
        Assert.Equal("512", again.ValueOf("maxKilobytes"));
        Assert.Equal("14", again.ValueOf("refreshDays"));
        Assert.Equal(
            "/admin/data?error=images",
            Loc(await again.SubmitAsync(owner, url, new Dictionary<string, string?> { ["maxKilobytes"] = "0" }))
        );

        var clear = RenderedForm.One(html, "/admin/data/images-clear");
        Assert.Equal([Token], clear.Names);
        Assert.True(clear.InsideConfirm, "clearing stored images must ask first");
        Assert.Equal("/admin/data?done=images-cleared", Loc(await clear.SubmitAsync(owner, url)));

        var home = RenderedForm.One(html, "/admin/data/refresh-home");
        Assert.Equal([Token], home.Names);
        Assert.Equal("/admin/data?done=nohome", Loc(await home.SubmitAsync(owner, url)));

        // Delete everything: the typed word is still needed, and the form asks before it shows the word.
        await db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc) VALUES ('alliance:1:A', 'alliance', '{}', 'Ok', UTC_TIMESTAMP(6))"
        );
        var all = RenderedForm.One(html, "/admin/data/delete-all");
        Assert.Equal([Token, "confirm"], all.Names);
        Assert.True(all.InsideConfirm, "deleting all stored data must ask first");
        Assert.Equal(
            "/admin/data?error=confirm",
            Loc(await all.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "delete" }))
        );
        Assert.Equal("/admin/data?error=confirm", Loc(await all.SubmitAsync(owner, url))); // nothing typed
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM stored_resources"));
        // After a refusal the page opens the question again with the field's message; otherwise it stays closed.
        var back = await PageAsync(owner, "/admin/data?error=confirm");
        Assert.Contains("<details class=\"k-confirm k-confirm--danger\" open=\"open\">", back);
        Assert.Contains("k-field-error", back);
        Assert.DoesNotContain("open=\"open\"", System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*-cat=[^>]*>", "")); // the shell nav opens its own category
        Assert.Equal(
            "/admin/data?done=deleted-all",
            Loc(await all.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "DELETE" }))
        );
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM stored_resources"));
    }

    // ---- Start from zero ----

    private sealed class RecordingFactoryReset : IFactoryReset
    {
        public readonly List<string> Actors = [];

        public Task RunAsync(string actor, CancellationToken ct = default)
        {
            Actors.Add(actor);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Reset_page_forms_keep_their_fields_and_stay_behind_a_typed_word_and_a_confirm()
    {
        var recorder = new RecordingFactoryReset();
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IFactoryReset>(recorder));
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES ('SEED1', 'active', UTC_TIMESTAMP(6), 'owner')"
        );
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/data/reset";

        var html = await PageAsync(owner, url);
        var wipe = RenderedForm.One(html, "/admin/data/reset");
        Assert.Equal([Token, "all", "confirm", "groups"], wipe.Names);
        // The submit sits behind a confirm that holds the typed word: the checkboxes stay visible, the button asks first.
        var wipeConfirm = Assert.Single(RenderedForm.Confirms(html), c => c.Contains("name=\"confirm\"", StringComparison.Ordinal) && !c.Contains("<form", StringComparison.Ordinal));
        Assert.Contains("type=\"submit\"", wipeConfirm);
        Assert.DoesNotContain("name=\"groups\"", wipeConfirm);
        foreach (var group in Enum.GetValues<DataGroup>())
            Assert.Contains($"data-reset-group=\"{group}\"", html);

        // No word, a wrong word, no group: refused, nothing wiped.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await wipe.SubmitAsync(owner, url, new Dictionary<string, string?> { ["groups"] = "GiftCodes", ["confirm"] = "delete" })).StatusCode
        );
        Assert.Equal(HttpStatusCode.BadRequest, (await wipe.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "DELETE" })).StatusCode);
        // The rendered form with nothing typed is refused too.
        Assert.Equal(HttpStatusCode.BadRequest, (await wipe.SubmitAsync(owner, url, new Dictionary<string, string?> { ["groups"] = "GiftCodes" })).StatusCode);
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_codes"));

        var started = await wipe.SubmitAsync(owner, url, new Dictionary<string, string?> { ["groups"] = "GiftCodes", ["confirm"] = "DELETE" });
        Assert.Equal("/admin/data/reset?done=started", Loc(started));
        await f.Services.GetRequiredService<DataReset>().Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM gift_codes"));

        // The whole-site reset: its own word, behind its own confirm, closed on arrival.
        html = await PageAsync(owner, url);
        var factory = RenderedForm.One(html, "/admin/data/reset/factory");
        Assert.Equal([Token, "confirm"], factory.Names);
        Assert.True(factory.InsideConfirm, "the whole-site reset must ask first");
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "DELETE" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.SubmitAsync(owner, url)).StatusCode); // nothing typed
        Assert.Empty(recorder.Actors);
        Assert.Equal("/admin/data/reset?done=factory", Loc(await factory.SubmitAsync(owner, url, new Dictionary<string, string?> { ["confirm"] = "FACTORY RESET" })));
        Assert.Single(recorder.Actors);

        // The page script's hooks.
        Assert.Contains("data-reset-form", html);
        Assert.Contains("data-reset-all", html);
        Assert.Contains("data-reset-group-box", html);
        Assert.Contains("data-reset-url=\"/admin/data/reset/status\"", html);
    }

    // ---- History ----

    [Fact]
    public async Task History_settings_form_keeps_every_field_and_saves_what_is_posted()
    {
        using var f = Site();
        var owner = await AdminSession.SignedInAsync(f);
        const string url = "/admin/history";

        var form = RenderedForm.One(await PageAsync(owner, url), "/admin/history/settings");
        Assert.Equal(
            new[]
            {
                Token,
                "DepartedTrackDays",
                "HistoryBaselineToleranceDays",
                "InactiveDays",
                "QuietMembersAnyAlliance",
                "QuietMembersDays",
                "SnapshotHourUtc",
                "SnapshotJobEnabled",
                "SnapshotLinkedPlayers",
                "SnapshotRetentionDays",
            }
                .Order(StringComparer.Ordinal)
                .ToArray(),
            form.Names
        );
        Assert.Equal("/admin/history?done=saved", Loc(await form.SubmitAsync(owner, url)));

        var changed = await form.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?>
            {
                ["SnapshotHourUtc"] = "5",
                ["DepartedTrackDays"] = "30",
                ["SnapshotRetentionDays"] = "400",
                ["InactiveDays"] = "9",
                ["HistoryBaselineToleranceDays"] = "3",
                ["QuietMembersDays"] = "21",
                ["SnapshotJobEnabled"] = null,
                ["SnapshotLinkedPlayers"] = "true",
                ["QuietMembersAnyAlliance"] = "true",
            }
        );
        Assert.Equal("/admin/history?done=saved", Loc(changed));
        var s = await SettingsAsync(f);
        Assert.Equal(5, s.SnapshotHourUtc);
        Assert.Equal(30, s.DepartedTrackDays);
        Assert.Equal(400, s.SnapshotRetentionDays);
        Assert.Equal(9, s.InactiveDays);
        Assert.Equal(3, s.HistoryBaselineToleranceDays);
        Assert.Equal(21, s.QuietMembersDays);
        Assert.False(s.SnapshotJobEnabled);
        Assert.True(s.SnapshotLinkedPlayers);
        Assert.True(s.QuietMembersAnyAlliance);

        var bad = await form.SubmitAsync(
            owner,
            url,
            new Dictionary<string, string?> { ["SnapshotHourUtc"] = "30", ["InactiveDays"] = "11" }
        );
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        var badHtml = await bad.Content.ReadAsStringAsync();
        Assert.Contains("data-admin-errors=\"SnapshotHourUtc\"", badHtml);
        Assert.Equal("11", RenderedForm.One(badHtml, "/admin/history/settings").ValueOf("InactiveDays"));
        Assert.Equal(9, (await SettingsAsync(f)).InactiveDays);
    }
}
