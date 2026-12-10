using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.Quota;

/// <summary>The planner against the real database and pages: observed spend, the daily record, and who may read and change what.</summary>
public class QuotaPlannerTests
{
    private static readonly DateOnly Day = new(2026, 12, 6);

    private static async Task InsertAsync(IMySqlDb db, DateTime utc, string source, string kind, int? keyId, int? remaining, string? error = null) =>
        await db.ExecuteAsync(
            "INSERT INTO api_calls (utc, source, kind, resource_key, status, error, key_id, remaining_day, max_age_seconds) VALUES (@utc, @source, @kind, @rk, 'Ok', @error, @keyId, @remaining, NULL)",
            new { utc, source, kind, rk = kind + ":1", error, keyId, remaining }
        );

    private static async Task SeedDayAsync(IMySqlDb db)
    {
        await db.ExecuteAsync("DELETE FROM api_calls");
        var t = Day.ToDateTime(new TimeOnly(10, 0));
        // One key, one day: 1000 -> 950 (spent 50), 950 -> 950 (free), 950 -> 900 (spent 50).
        await InsertAsync(db, t, "snapshot", "players", 1, 1000);
        await InsertAsync(db, t.AddMinutes(1), "snapshot", "players", 1, 950);
        await InsertAsync(db, t.AddMinutes(2), "snapshot", "players", 1, 950);
        await InsertAsync(db, t.AddMinutes(3), "snapshot", "players", 1, 900);
        // The next day starts a new run of the same key: its first call has nothing to compare with.
        await InsertAsync(db, Day.AddDays(1).ToDateTime(new TimeOnly(1, 0)), "snapshot", "players", 1, 5000);
        // The website: one answered and one that was not used. Neither is an API call.
        await InsertAsync(db, t.AddMinutes(4), ApiCallSource.Visitor, "player", null, null, "site");
        await InsertAsync(db, t.AddMinutes(5), ApiCallSource.Visitor, "player", null, null, "site_miss");
    }

    [Fact]
    public async Task Observed_reads_calls_charged_and_the_units_of_quota_spent_by_day_source_and_kind()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedDayAsync(db);
        var calls = f.Services.GetRequiredService<ApiCallLog>();

        var rows = await calls.ObservedAsync(Day, Day.AddDays(1));
        var row = Assert.Single(rows);
        Assert.Equal((Day, "snapshot", "players", 4L, 2L, 100L), (row.Day, row.Source, row.Kind, row.Calls, row.Charged, row.Spent));

        var site = Assert.Single(await calls.SiteKindsAsync(Day, Day.AddDays(1)));
        Assert.Equal(("player", 1L, 1L), (site.Kind, site.Answered, site.NotUsed));
    }

    [Fact]
    public async Task Keys_of_one_account_group_share_one_allowance_so_their_drops_are_not_counted_per_key()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM api_calls");
        await db.ExecuteAsync("DELETE FROM api_keys WHERE id IN (9101, 9102)");
        foreach (var id in new[] { 9101, 9102 })
            await db.ExecuteAsync(
                "INSERT INTO api_keys (id, label, encrypted_key, last4, enabled, invalid, created_utc, account_group) VALUES (@id, 'k', 'x', '0000', 1, 0, UTC_TIMESTAMP(6), 'default')",
                new { id }
            );
        var t = Day.ToDateTime(new TimeOnly(10, 0));
        // Both keys read the same shared allowance, alternating: 1000 -> 950 -> 900 -> 850. Spent is 150, not 150 + a second key's view of it.
        await InsertAsync(db, t, "snapshot", "players", 9101, 1000);
        await InsertAsync(db, t.AddMinutes(1), "snapshot", "players", 9102, 950);
        await InsertAsync(db, t.AddMinutes(2), "snapshot", "players", 9101, 900);
        await InsertAsync(db, t.AddMinutes(3), "snapshot", "players", 9102, 850);
        try
        {
            var row = Assert.Single(await f.Services.GetRequiredService<ApiCallLog>().ObservedAsync(Day, Day.AddDays(1)));
            Assert.Equal((4L, 3L, 150L), (row.Calls, row.Charged, row.Spent));
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM api_keys WHERE id IN (9101, 9102)");
        }
    }

    [Fact]
    public async Task The_visitors_lane_is_counted_in_quota_units_not_requests()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM api_calls");
        // Visitor batch reads that cost 50 units each: 1000 -> 950 -> 900 -> 850 on one key.
        var t = DateTime.UtcNow.Date.AddDays(-1).AddHours(10); // yesterday: the facts read the last full days only
        await InsertAsync(db, t, ApiCallSource.Visitor, "players", 1, 1000);
        await InsertAsync(db, t.AddMinutes(1), ApiCallSource.Visitor, "players", 1, 950);
        await InsertAsync(db, t.AddMinutes(2), ApiCallSource.Visitor, "players", 1, 900);
        await InsertAsync(db, t.AddMinutes(3), ApiCallSource.Visitor, "players", 1, 850);

        var facts = await f.Services.GetRequiredService<Kingshot_Utils.Features.Quota.QuotaFactsService>().GetAsync();

        var cost = facts.Observed["players"].CostFactor;
        Assert.True(cost > 1, $"cost factor {cost}");
        var requestsPerDay = facts.BySourceKind.Where(r => r.Source == ApiCallSource.Visitor).Sum(r => r.AvgPerDay);
        Assert.Equal(requestsPerDay * cost, facts.VisitorCallsPerDay, 6);
    }

    [Fact]
    public async Task The_daily_job_records_yesterday_once_planned_beside_observed_and_prunes_old_days()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedDayAsync(db);
        await db.ExecuteAsync("DELETE FROM quota_plan_days");
        var store = f.Services.GetRequiredService<QuotaPlanStore>();
        await store.SaveDayAsync([new QuotaPlanDay(new DateOnly(2026, 1, 1), "snapshot.job", 5, 5, 5)]);
        var job = new QuotaPlanJob(
            f.Services.GetRequiredService<IQuotaPlanner>(),
            store,
            f.Services.GetRequiredService<ApiCallLog>(),
            f.Services.GetRequiredService<ISettings>(),
            TimeProvider.System
        );

        await job.RunOnceAsync(new DateTimeOffset(2026, 12, 7, 0, 5, 0, TimeSpan.Zero), CancellationToken.None);
        Assert.Empty(await store.DayAsync(Day)); // before 00:10 UTC nothing is written

        await job.RunOnceAsync(new DateTimeOffset(2026, 12, 7, 0, 30, 0, TimeSpan.Zero), CancellationToken.None);
        var rows = await store.DayAsync(Day);
        var consumers = f.Services.GetRequiredService<IEnumerable<IQuotaConsumer>>().Select(c => c.FeatureKey).Order().ToList();
        Assert.Equal(consumers, rows.Select(r => r.ConsumerKey).ToList());
        var snapshot = rows.Single(r => r.ConsumerKey == "snapshot.job");
        Assert.Equal(4, snapshot.Observed);
        Assert.Equal(2, snapshot.ObservedCharged);
        Assert.Equal(0, rows.Single(r => r.ConsumerKey == "crawler").Observed);
        Assert.Empty(await store.DayAsync(new DateOnly(2026, 1, 1))); // older than quota.plan_keep_days

        await store.SaveDayAsync([snapshot with { Planned = 99 }]);
        await job.RunOnceAsync(new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero), CancellationToken.None);
        Assert.Equal(99, (await store.DayAsync(Day)).Single(r => r.ConsumerKey == "snapshot.job").Planned); // a recorded day is not rewritten

        var history = await store.HistoryAsync(new DateOnly(2026, 12, 7), 14);
        Assert.Equal(Day, Assert.Single(history).Day);
    }

    [Fact]
    public async Task A_day_is_saved_whole_or_not_at_all()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<QuotaPlanStore>();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM quota_plan_days");
        var bad = new QuotaPlanDay(Day, new string('x', 80), 1, 1, 1); // longer than the column: the second row fails
        await Assert.ThrowsAnyAsync<Exception>(() => store.SaveDayAsync([new QuotaPlanDay(Day, "a", 1, 1, 1), bad]));
        Assert.False(await store.HasDayAsync(Day));
    }

    private static SiteFactory SiteWithKey(int daily = 10_000)
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Result = new(
            MightPulseStatus.Ok,
            new UsageDto
            {
                Mighty = false,
                Daily = new UsageWindowDto { Used = 1_000, Limit = daily },
                Minute = new UsageWindowDto { Used = 10, Limit = 100 },
            }
        );
        return new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
        });
    }

    [Fact]
    public async Task Anonymous_visitors_are_refused()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/quota")).StatusCode);
    }

    [Fact]
    public async Task Without_keys_the_page_shows_every_consumer_and_says_it_cannot_compare()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var html = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();

        foreach (var key in new[] { "home.refresh", "home.kvk-scores", "snapshot.job", "roster.sync", "refresh.on-view", "crawler", "visitors.pages" })
            Assert.Contains($"data-quota-consumer=\"{key}\"", html);
        Assert.Contains("Cannot compare: no key limits known.", html);
        Assert.Contains("data-quota-verdict=\"Unknown\"", html);
        Assert.Contains("data-settings-group=\"quota\"", html);
        Assert.Contains("No days recorded yet", html);
        // No monthly amount is set by default: only the monthly tile shows, reading "Not set".
        Assert.Contains("data-stat=\"cost-month\"", html);
        Assert.Contains("Not set", html);
        Assert.DoesNotContain("data-stat=\"cost-day\"", html);
    }

    [Fact]
    public async Task With_a_key_the_page_compares_the_plan_with_the_capacity()
    {
        using var f = SiteWithKey();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        var html = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();

        Assert.Contains("10,000", html);
        Assert.Contains("data-quota-scenario=\"NormalDay\" data-quota-verdict=\"Fits\"", html);
        Assert.Contains("data-quota-scenario=\"KvkPrepDay\"", html);
        Assert.DoesNotContain("data-quota-state=\"no-keys\"", html);
        Assert.Contains("Plan fits:", html);
    }

    [Fact]
    public async Task The_what_if_recalculates_without_saving_anything()
    {
        using var f = SiteWithKey();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        Assert.False((await settings.GetAsync()).CrawlerEnabled);

        var html = await (await admin.GetAsync("/admin/quota?whatif=1&on=crawler")).Content.ReadAsStringAsync();
        Assert.Contains("data-quota-state=\"what-if\"", html);
        Assert.Matches("data-quota-consumer=\"crawler\" data-enabled=\"1\"", html);
        Assert.Matches("data-quota-consumer=\"snapshot.job\" data-enabled=\"0\"", html);
        Assert.False((await settings.GetAsync()).CrawlerEnabled);

        var plain = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-quota-state=\"what-if\"", plain);
        Assert.Matches("data-quota-consumer=\"crawler\" data-enabled=\"0\"", plain);
    }

    [Fact]
    public async Task The_page_renders_in_arabic()
    {
        using var f = SiteWithKey();
        var admin = await AdminSession.SignedInAsync(f);
        admin.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        await UsageCheckTestSupport.CheckedAsync(f);
        var html = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();
        Assert.Contains("مخطط الحصة", html);
        Assert.Contains("الخطة مناسبة", html);
        Assert.DoesNotContain("Admin.Quota.", html);
    }

    private static async Task<UserSession> ManagerAsync(SiteFactory f)
    {
        var identity = new ExternalIdentity("Google", "mgr-quota", "Manager Mona", null, false, null);
        var created = (SignInOutcome.Created)await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(identity);
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(created.User.Id, true);
        return await UserSession.SignedInAsync(f, identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_manager_reads_the_page_and_runs_the_what_if_but_can_never_save_its_settings(bool canChange)
    {
        using var f = NewFactory();
        await OwnerAsync(f); // with no owner yet, a signed-in non-owner is sent to the claim form instead of getting a 403
        await f.Services.GetRequiredService<ManagerAccess>().SetSwitchesAsync(true, canChange);
        var mgr = await ManagerAsync(f);

        var res = await mgr.GetAsync("/admin/quota?whatif=1&on=crawler");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-quota-state=\"what-if\"", html);
        Assert.Contains("data-settings-group=\"quota\"", html);
        Assert.Contains("data-readonly=\"true\"", html);
        Assert.DoesNotContain("Save settings", html);
        Assert.Contains("href=\"/admin/quota\"", html); // the nav lists the page for staff

        var refused = await mgr.PostFormAsync("/admin/quota", "/admin/settings/group/quota", new() { ["setting:quota.warn_percent"] = "10", ["returnUrl"] = "/admin/quota" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(70, await f.Services.GetRequiredService<ISettings>().GetAsync(QuotaSettings.WarnPercent));
    }

    [Fact]
    public async Task The_owner_saves_the_planner_settings_from_the_page_and_the_verdict_follows()
    {
        using var f = SiteWithKey();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);

        var form = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();
        Assert.Contains("Save settings", form);
        var saved = await admin.PostFormAsync(
            "/admin/quota",
            "/admin/settings/group/quota",
            new() { ["setting:quota.warn_percent"] = "2", ["setting:quota.headroom_percent"] = "3", ["returnUrl"] = "/admin/quota" }
        );
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal("/admin/quota", saved.Headers.Location!.OriginalString);

        // 2 and 3 are below the least the setting allows (10): nothing is saved and the page keeps the old verdict.
        Assert.Equal(70, await f.Services.GetRequiredService<ISettings>().GetAsync(QuotaSettings.WarnPercent));

        var ok = await admin.PostFormAsync(
            "/admin/quota",
            "/admin/settings/group/quota",
            new() { ["setting:quota.warn_percent"] = "10", ["setting:quota.headroom_percent"] = "10", ["setting:quota.visitor_floor"] = "2000", ["returnUrl"] = "/admin/quota" }
        );
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(2_000, await f.Services.GetRequiredService<ISettings>().GetAsync(QuotaSettings.VisitorFloor));
        var html = await (await admin.GetAsync("/admin/quota")).Content.ReadAsStringAsync();
        Assert.Contains("data-quota-scenario=\"NormalDay\" data-quota-verdict=\"Over\"", html); // 2,000 visitor calls of 10,000 is 20%, above the 10% limit
    }

    [Fact]
    public async Task The_planner_makes_no_mightpulse_data_call()
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Result = new(MightPulseStatus.Ok, new UsageDto { Daily = new UsageWindowDto { Used = 0, Limit = 5_000 }, Minute = new UsageWindowDto { Used = 0, Limit = 60 } });
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
        });
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        var usageCalls = fake.Usage.Calls;
        await admin.GetAsync("/admin/quota");
        await admin.GetAsync("/admin/quota?whatif=1&on=crawler&on=snapshot.job");
        var plan = await f.Services.GetRequiredService<IQuotaPlanner>().BuildAsync(null, CancellationToken.None);
        Assert.Equal(5_000, plan.Facts.DailyCapacity);
        Assert.Equal(usageCalls, fake.Usage.Calls); // /usage was read by the check only, never by the planner
    }
}
