using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Admin;

public class AdminJobsPanelTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Stall = TimeSpan.FromMinutes(30);

    private static readonly string[] Order = [JobNames.Crawler, JobNames.RosterSync, JobNames.GiftRedeem, JobNames.GiftCodes, JobNames.SearchRebuild, JobNames.ChangeDetection, JobNames.ScheduleMapping, JobNames.Transfers];

    private static JobStatusRow Row(string job, JobState state, DateTimeOffset? updated = null, string? error = null) =>
        new(job, state, null, Now.AddMinutes(-5), error, null, null, null, updated ?? Now);

    // --------------------------------------------------------------- the rows --

    [Fact]
    public void All_jobs_are_listed_in_order_even_when_none_has_reported()
    {
        var rows = JobRows.Build([], Now, Stall);

        Assert.Equal(Order, rows.Select(r => r.Job));
        Assert.All(rows, r => Assert.Equal(JobDisplay.NotRun, r.State));
        Assert.All(rows, r => Assert.False(r.NeedsAttention));
        Assert.Equal(NextRunKind.OnDemand, rows.Single(r => r.Job == JobNames.SearchRebuild).Next);
        Assert.Equal(NextRunKind.Unknown, rows.Single(r => r.Job == JobNames.Crawler).Next);
    }

    [Fact]
    public void Each_stored_state_maps_and_a_silent_running_or_idle_job_is_stalled()
    {
        var rows = JobRows.Build(
            [
                Row(JobNames.Crawler, JobState.Running, Now.AddHours(-2)),
                Row(JobNames.RosterSync, JobState.Failed, Now.AddHours(-2), "boom"),
                Row(JobNames.GiftRedeem, JobState.Paused, Now.AddHours(-2)),
                Row(JobNames.GiftCodes, JobState.Off, Now.AddHours(-2)),
                Row(JobNames.SearchRebuild, JobState.Idle, Now.AddHours(-2)),
            ],
            Now,
            Stall
        );

        Assert.Equal(
            [JobDisplay.Stalled, JobDisplay.Failed, JobDisplay.Paused, JobDisplay.Off, JobDisplay.Idle, JobDisplay.NotRun, JobDisplay.NotRun, JobDisplay.NotRun],
            rows.Select(r => r.State)
        );
    }

    [Fact]
    public void A_slow_crawler_tick_is_not_stalled_until_two_ticks_have_passed()
    {
        var idle = Row(JobNames.Crawler, JobState.Idle, Now.AddMinutes(-40));

        // An hourly tick: a report 40 minutes old is normal, one older than two ticks is not.
        Assert.Equal(JobDisplay.Idle, JobRows.Build([idle], Now, Stall, crawlerTickSeconds: 3600)[0].State);
        var old = Row(JobNames.Crawler, JobState.Idle, Now.AddHours(-2).AddSeconds(-1));
        Assert.Equal(JobDisplay.Stalled, JobRows.Build([old], Now, Stall, crawlerTickSeconds: 3600)[0].State);
        // The default 30 s tick keeps the owner's 30 minutes.
        Assert.Equal(JobDisplay.Stalled, JobRows.Build([idle], Now, Stall)[0].State);
    }

    [Fact]
    public void The_stall_time_is_never_shorter_than_two_wake_ups_of_the_job_and_the_rebuild_keeps_the_plain_time()
    {
        var five = TimeSpan.FromMinutes(5);

        Assert.Equal(TimeSpan.FromMinutes(10), JobRows.EffectiveStall(JobNames.RosterSync, five, 30));
        Assert.Equal(five, JobRows.EffectiveStall(JobNames.GiftCodes, five, 30));
        Assert.Equal(five, JobRows.EffectiveStall(JobNames.GiftRedeem, five, 30));
        Assert.Equal(five, JobRows.EffectiveStall(JobNames.SearchRebuild, five, 3600));
        Assert.Equal(TimeSpan.FromSeconds(7200), JobRows.EffectiveStall(JobNames.Crawler, five, 3600));
    }

    [Fact]
    public void Failed_and_stalled_raise_an_attention_item_and_the_rest_do_not()
    {
        var rows = JobRows.Build(
            [Row(JobNames.RosterSync, JobState.Failed, error: "https://x/?key=SECRET"), Row(JobNames.GiftCodes, JobState.Running, Now.AddHours(-1)), Row(JobNames.GiftRedeem, JobState.Paused)],
            Now,
            Stall
        );

        var items = rows.Select(AttentionRules.Job).Where(i => i is not null).ToList();

        Assert.Equal(["job-roster-sync", "job-gift-codes"], items.Select(i => i!.Id));
        Assert.All(items, i => Assert.Equal(AttentionLevel.Bad, i!.Level));
        Assert.All(items, i => Assert.Empty(i!.SummaryArgs));
        Assert.Equal("/admin/gift-codes", items[1]!.Href);
    }

    // ------------------------------------------------------------ the service --

    private sealed class DownDb : IMySqlDb
    {
        private static InvalidOperationException Down() => new("down");

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) => throw Down();

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) => throw Down();

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw Down();

        public Task<T?> QuerySingleOrDefaultAsync<T>(string sql, object? param = null, bool readOnly = false, CancellationToken ct = default) =>
            throw Down();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) => throw Down();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw Down();
    }

    private static AdminOverviewService ServiceWith(IServiceProvider sp, JobStatus jobs, TimeProvider time) =>
        new(
            sp.GetRequiredService<AdminOverviewStore>(),
            sp.GetRequiredService<ApiKeyPool>(),
            sp.GetRequiredService<ApiKeyStore>(),
            sp.GetRequiredService<GiftRedeemService>(),
            sp.GetRequiredService<IRedeemExits>(),
            sp.GetRequiredService<CrawlerJob>(),
            jobs,
            sp.GetRequiredService<ISiteSettingsService>(),
            sp.GetRequiredService<Kingshot_Utils.Features.AdminSite.INeedsYouService>(),
            sp.GetRequiredService<Kingshot_Utils.Settings.ISettings>(),
            time,
            NullLogger<AdminOverviewService>.Instance
        );

    [Fact]
    public async Task Service_shows_the_stored_reports_and_raises_items_for_failed_and_stalled()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM job_status");
        var clock = new FakeTimeProvider(Now.AddHours(-3));
        var jobs = new JobStatus(db, clock);
        await jobs.StartedAsync(JobNames.GiftCodes); // never finishes: three hours of silence
        clock.SetUtcNow(Now);
        await jobs.FailedAsync(JobNames.RosterSync, "roster boom", null);
        await jobs.SucceededAsync(JobNames.GiftRedeem, Now.AddMinutes(1), 4);

        var overview = await ServiceWith(sp, jobs, new FakeTimeProvider(Now)).GetAsync();

        Assert.NotNull(overview.Jobs);
        Assert.False(overview.Jobs!.Unknown);
        Assert.Equal(Order, overview.Jobs.Rows.Select(r => r.Job));
        Assert.Equal(
            [JobDisplay.NotRun, JobDisplay.Failed, JobDisplay.Idle, JobDisplay.Stalled, JobDisplay.NotRun, JobDisplay.NotRun, JobDisplay.NotRun, JobDisplay.NotRun],
            overview.Jobs.Rows.Select(r => r.State)
        );
        Assert.Equal(4, overview.Jobs.Rows[2].Backlog);
        var ids = overview.Attention.Select(i => i.Id).ToList();
        Assert.Contains("job-roster-sync", ids);
        Assert.Contains("job-gift-codes", ids);
        Assert.DoesNotContain("job-gift-redeem", ids);
    }

    [Fact]
    public async Task Service_shows_Unknown_when_the_reports_cannot_be_read_and_still_returns_the_tiles()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;

        var overview = await ServiceWith(sp, new JobStatus(new DownDb(), TimeProvider.System), TimeProvider.System).GetAsync();

        Assert.True(overview.Jobs!.Unknown);
        Assert.Empty(overview.Jobs.Rows);
        Assert.Equal(7, overview.Items.Count); // the nine tiles less claims and codes, which the Needs you queue (on by default) carries
        Assert.DoesNotContain(overview.Items, i => i.Id.StartsWith("job-", StringComparison.Ordinal));
    }

    // -------------------------------------------------------------- the page --

    private static string Panel(string html)
    {
        var start = html.IndexOf("data-overview-jobs", StringComparison.Ordinal);
        Assert.True(start >= 0, "the Background jobs panel is missing");
        return html[start..html.IndexOf("</section>", start, StringComparison.Ordinal)];
    }

    private static string Row(string html, string job)
    {
        var start = html.IndexOf($"data-job=\"{job}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"row {job} is missing");
        return html[start..html.IndexOf("</li>", start, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Page_lists_all_rows_with_states_times_and_an_encoded_folded_error()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync("DELETE FROM job_status");
        var jobs = new JobStatus(db, TimeProvider.System);
        await jobs.SucceededAsync(JobNames.Crawler, DateTimeOffset.UtcNow.AddMinutes(5), 12);
        await jobs.FailedAsync(JobNames.GiftCodes, "<script>alert(1)</script> failed", null);
        await jobs.SetStateAsync(JobNames.SearchRebuild, JobState.Idle, null, null, "Stopped by the owner");
        var owner = await AdminSession.SignedInAsync(f);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        var panel = Panel(html);
        Assert.Equal(JobNames.All.Count, System.Text.RegularExpressions.Regex.Matches(panel, "data-job=\"").Count);
        Assert.True(panel.IndexOf("data-job=\"crawler\"", StringComparison.Ordinal) < panel.IndexOf("data-job=\"roster-sync\"", StringComparison.Ordinal));
        var crawler = Row(panel, "crawler");
        Assert.Contains("data-state=\"Idle\"", crawler);
        Assert.Contains("data-local=\"both\"", crawler);
        Assert.Contains("data-job-backlog>12<", crawler);
        Assert.Contains("data-state=\"NotRun\"", Row(panel, "roster-sync"));
        var codes = Row(panel, "gift-codes");
        Assert.Contains("data-state=\"Failed\"", codes);
        Assert.Contains("k-fold", codes);
        Assert.Contains("&lt;script&gt;", codes);
        Assert.DoesNotContain("<script>alert(1)", html);
        var rebuild = Row(panel, "search-rebuild");
        Assert.Contains("data-state=\"Idle\"", rebuild);
        Assert.Contains("Stopped by the owner", rebuild);
        Assert.Contains("On demand", rebuild);
        Assert.Contains("data-job-actions", rebuild);
        Assert.Contains("data-overview-item=\"job-gift-codes\"", html);
    }

    [Fact]
    public async Task Page_renders_in_Arabic_with_the_panel()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        var panel = Panel(html);
        Assert.Contains("المهام الخلفية", html);
        Assert.Contains("مزامنة قوائم الأعضاء", panel);
        Assert.Contains("عند الطلب", Row(panel, "search-rebuild"));
    }

    [Fact]
    public async Task Page_still_renders_when_the_job_reports_cannot_be_read()
    {
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton(new JobStatus(new DownDb(), TimeProvider.System)));
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-jobs-unknown", Panel(html));
    }
}
