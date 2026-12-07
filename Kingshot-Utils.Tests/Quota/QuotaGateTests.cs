using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Quota;

/// <summary>The switch-on check (§4.2): the comparison of two plans with no database, then the real forms that call it.</summary>
public class QuotaGateTests
{
    private sealed class Fake(string key, double perDay, string enabledKey = "", bool info = false, string tag = "test") : IQuotaConsumer
    {
        public string FeatureKey => key;
        public string LabelKey => "Quota.Consumer.Visitors";
        public string EnabledSettingKey => enabledKey;
        public IReadOnlyList<string> SourceTags { get; } = [tag];
        public bool Informational => info;
        public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
            [new QuotaLine("GET /x", "", "Admin.Quota.Freq.OnceADay", ctx.Scenario == QuotaScenario.KvkPrepDay ? perDay * 2 : perDay, CostClass.Charged, 1, false, "player")];
    }

    private static QuotaFacts Facts(int daily = 10_000) => QuotaFacts.Empty with { DailyCapacity = daily, BackgroundDailyCapacity = daily * 7 / 10, PerMinuteCapacity = 100, ActiveKeys = 1 };

    private static QuotaPlan Plan(IQuotaConsumer[] c, Dictionary<string, bool>? whatIf = null, int daily = 10_000) =>
        QuotaCalculator.Build(c, new SiteSettings(), new SettingsView(new Dictionary<string, object>()), Facts(daily), whatIf);

    [Fact]
    public void Switching_a_feature_on_lists_what_it_adds_on_each_kind_of_day_and_the_plan_before_and_after()
    {
        IQuotaConsumer[] c = [new Fake("f.live", 1_000, "site.CrawlerEnabled"), new Fake("other", 500)];
        var before = Plan(c);
        var after = Plan(c, new() { ["f.live"] = true });
        var check = QuotaGate.Compare(before, after, "f.live", true, "f.live");

        var item = Assert.Single(check.Items);
        Assert.Equal((1_000d, 2_000d, true), (item.AddedNormal, item.AddedKvkPrep, item.TurnedOn));
        Assert.Single(item.Lines);
        Assert.True(check.NeedsPanel);
        Assert.Equal(QuotaScenario.KvkPrepDay, check.After.Scenario);
        Assert.Equal(check.After.Scenario, check.Before.Scenario);
        Assert.Equal((500 + 1_000) / 100.0, check.Before.Percent); // visitors floor 500 + the other consumer's 500 doubled on a prep day
        Assert.Equal((500 + 1_000 + 2_000) / 100.0, check.After.Percent);
        Assert.Equal(QuotaVerdict.Fits, check.Verdict);
        Assert.False(check.RequiresOverride);
    }

    [Fact]
    public void An_Over_plan_needs_the_override_and_switching_off_or_changing_nothing_needs_no_panel()
    {
        IQuotaConsumer[] c = [new Fake("f.big", 4_500, "site.CrawlerEnabled")];
        var off = Plan(c);
        var on = Plan(c, new() { ["f.big"] = true });
        var turnOn = QuotaGate.Compare(off, on, "f.big", true, "f.big");
        Assert.Equal(QuotaVerdict.Over, turnOn.Verdict); // 500 + 9,000 of 10,000 on a prep day
        Assert.True(turnOn.RequiresOverride);

        var turnOff = QuotaGate.Compare(on, off, "f.big", false, "f.big");
        Assert.False(turnOff.NeedsPanel);
        Assert.False(turnOff.RequiresOverride);

        var same = QuotaGate.Compare(on, on, "f.big", true, "f.big");
        Assert.False(same.NeedsPanel); // already on, nothing lowered: nothing added
    }

    [Fact]
    public void A_change_with_no_feature_lists_every_feature_that_grows_and_a_feature_without_a_consumer_is_unknown()
    {
        IQuotaConsumer[] on = [new Fake("a", 100), new Fake("b", 300), new Fake("info", 9_000, info: true)];
        var before = Plan(on);
        // The "after" plan is the same consumers with a's lines doubled: modelled as a second plan with other numbers.
        var after = Plan([new Fake("a", 200), new Fake("b", 300), new Fake("info", 9_999, info: true)]);
        var check = QuotaGate.Compare(before, after, "", true, null);
        Assert.Equal(["a"], check.Items.Select(i => i.Consumer.FeatureKey)); // b is unchanged, the informational line is never counted
        Assert.False(check.TurnsSomethingOn);

        var unknown = QuotaGate.Compare(before, Plan(on, new() { ["nope"] = true }), "nope", true, "nope");
        Assert.False(unknown.Known);
        Assert.False(unknown.NeedsPanel);
    }

    [Fact]
    public void Room_freed_by_switching_a_feature_off_is_not_added_work_for_a_line_that_fills_the_room()
    {
        var snap = new Fake("snap", 4_000, "site.SnapshotJobEnabled", tag: "snapshot");
        var crawler = new Filler("crawl", "site.CrawlerEnabled", own: true);
        var site = new SiteSettings { CrawlerEnabled = true, SnapshotJobEnabled = true };
        var view = new SettingsView(new Dictionary<string, object>());
        var facts = Facts() with { BackgroundDailyCapacity = 6_000 };
        var before = QuotaCalculator.Build([snap, crawler], site, view, facts, null);
        var after = QuotaCalculator.Build([snap, crawler], site, view, facts, new Dictionary<string, bool> { ["snap"] = false });
        var crawlBefore = before.Consumers.Single(c => c.Consumer.FeatureKey == "crawl").Normal.Charged;
        var crawlAfter = after.Consumers.Single(c => c.Consumer.FeatureKey == "crawl").Normal.Charged;
        Assert.True(crawlAfter > crawlBefore); // the crawler's clipped estimate did grow

        var check = QuotaGate.Compare(before, after, "snap", false, null);
        Assert.False(check.NeedsPanel);
        Assert.False(check.RequiresOverride);
    }

    private sealed class Filler(string key, string enabledKey, bool own) : IQuotaConsumer
    {
        public string FeatureKey => key;
        public string LabelKey => "Quota.Consumer.Visitors";
        public string EnabledSettingKey => enabledKey;
        public IReadOnlyList<string> SourceTags { get; } = ["test"];
        public bool OwnBudget => own;
        public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
            [new QuotaLine("GET /c", "", "Admin.Quota.Freq.OnceADay", 9_000, CostClass.Charged, 1, false, "player", FillsRemaining: true)];
    }

    [Fact]
    public void An_unknown_capacity_still_shows_the_added_calls()
    {
        IQuotaConsumer[] c = [new Fake("f", 1_000, "site.CrawlerEnabled")];
        var check = QuotaGate.Compare(Plan(c, daily: 0), Plan(c, new() { ["f"] = true }, daily: 0), "f", true, "f");
        Assert.True(check.NeedsPanel);
        Assert.False(check.CapacityKnown);
        Assert.False(check.RequiresOverride);
    }

    private static SiteFactory Site(int daily = 10_000)
    {
        var fake = new FakeMightPulseClient();
        fake.Usage.Result = new(
            MightPulseStatus.Ok,
            new UsageDto { Mighty = false, Daily = new UsageWindowDto { Used = 0, Limit = daily }, Minute = new UsageWindowDto { Used = 0, Limit = 100 } }
        );
        return new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
            s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            s.AddSingleton<IQuotaConsumer>(new Fake("gate.test", 1_000, "site.SnapshotJobEnabled"));
            s.AddSingleton<IQuotaConsumer>(new Fake("gate.group", 1_000, "quota.use_observed_cost"));
        });
    }

    private static Dictionary<string, string> HistoryForm(string enabled) =>
        new()
        {
            ["SnapshotJobEnabled"] = enabled,
            ["SnapshotHourUtc"] = "3",
            ["SnapshotRetentionDays"] = "100",
            ["DepartedTrackDays"] = "20",
            ["InactiveDays"] = "10",
            ["HistoryBaselineToleranceDays"] = "2",
            ["QuietMembersDays"] = "14",
        };

    // The snapshot job's switch starts on; the checks are about turning it on.
    private static async Task SwitchedOffAsync(AdminSession admin, ISiteSettingsService settings)
    {
        var off = await admin.PostFormAsync("/admin/history", "/admin/history/settings", HistoryForm("false"));
        Assert.Contains("done=saved", off.Headers.Location!.OriginalString);
        Assert.False((await settings.GetAsync()).SnapshotJobEnabled);
    }

    [Fact]
    public async Task A_legacy_switch_form_shows_the_check_first_and_saves_only_when_confirmed()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SwitchedOffAsync(admin, settings);

        var panel = await admin.PostFormAsync("/admin/history", "/admin/history/settings", HistoryForm("true"));
        Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
        var html = await panel.Content.ReadAsStringAsync();
        Assert.Contains("data-quota-gate=\"ok\"", html);
        Assert.Contains("name=\"quotaConfirm\"", html);
        Assert.DoesNotContain("name=\"overrideQuota\"", html);
        Assert.Contains("name=\"SnapshotHourUtc\" value=\"3\"", html); // the form travels with the panel
        Assert.False((await settings.GetAsync()).SnapshotJobEnabled);

        var saved = await admin.PostFormAsync("/admin/history", "/admin/history/settings", new(HistoryForm("true")) { ["quotaConfirm"] = "1" });
        Assert.Contains("done=saved", saved.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).SnapshotJobEnabled);

        // Already on and nothing else grows: saving again shows no panel; switching off never does.
        var again = await admin.PostFormAsync("/admin/history", "/admin/history/settings", HistoryForm("true"));
        Assert.Contains("done=saved", again.Headers.Location!.OriginalString);
        var off = await admin.PostFormAsync("/admin/history", "/admin/history/settings", HistoryForm("false"));
        Assert.Contains("done=saved", off.Headers.Location!.OriginalString);
        Assert.False((await settings.GetAsync()).SnapshotJobEnabled);
    }

    [Fact]
    public async Task An_Over_plan_needs_the_override_field_and_the_override_is_written_to_the_audit_log()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        await f.Services.GetRequiredService<ISettings>().SetAsync("quota.visitor_floor", "9000", "test");
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SwitchedOffAsync(admin, settings);

        var panel = await admin.PostFormAsync("/admin/history", "/admin/history/settings", new(HistoryForm("true")) { ["quotaConfirm"] = "1" });
        var html = await panel.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, panel.StatusCode); // a plain confirmation is not enough when the plan is Over
        Assert.Contains("data-quota-gate=\"over\"", html);
        Assert.Contains("name=\"overrideQuota\"", html);
        Assert.False((await settings.GetAsync()).SnapshotJobEnabled);

        var saved = await admin.PostFormAsync("/admin/history", "/admin/history/settings", new(HistoryForm("true")) { ["quotaConfirm"] = "1", ["overrideQuota"] = "1" });
        Assert.Contains("done=saved", saved.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).SnapshotJobEnabled);

        var db = f.Services.GetRequiredService<IMySqlDb>();
        var rows = (await db.QueryAsync<string>("SELECT CONCAT_WS('|', target, details) FROM audit_log WHERE action = 'quota.override'")).ToList();
        var row = Assert.Single(rows);
        Assert.Contains("gate.test", row);
        Assert.Contains("%", row);
    }

    [Fact]
    public async Task The_generic_group_form_checks_a_catalog_switch_and_leaves_other_saves_alone()
    {
        using var f = Site();
        var admin = await AdminSession.SignedInAsync(f);
        await UsageCheckTestSupport.CheckedAsync(f);
        var settings = f.Services.GetRequiredService<ISettings>();

        // A setting that adds no calls goes straight through.
        var plain = await admin.PostFormAsync("/admin/quota", "/admin/settings/group/quota", new() { ["setting:quota.warn_percent"] = "60", ["returnUrl"] = "/admin/quota" });
        Assert.Equal(HttpStatusCode.Redirect, plain.StatusCode);
        Assert.Equal(60, await settings.GetAsync(QuotaSettings.WarnPercent));

        // A catalog switch that a consumer reads (a test consumer borrows quota.use_observed_cost): off is stored, on needs the confirmation.
        await settings.SetAsync("quota.use_observed_cost", "false", "test");
        var form = new Dictionary<string, string> { ["setting:quota.use_observed_cost"] = "true", ["returnUrl"] = "/admin/quota" };
        var panel = await admin.PostFormAsync("/admin/quota", "/admin/settings/group/quota", form);
        Assert.Equal(HttpStatusCode.OK, panel.StatusCode);
        var html = await panel.Content.ReadAsStringAsync();
        Assert.Contains("data-quota-gate-item=\"gate.group\"", html);
        Assert.Contains("href=\"/admin/quota\"", html); // Cancel goes back to the page that holds the form
        Assert.False(await settings.GetAsync(QuotaSettings.UseObservedCost));

        var saved = await admin.PostFormAsync("/admin/quota", "/admin/settings/group/quota", new(form) { ["quotaConfirm"] = "1" });
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.True(await settings.GetAsync(QuotaSettings.UseObservedCost));
    }
}
