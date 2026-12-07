using Kingshot_Utils.Paging;
using System.Net;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The owner's Pause and Resume on the Overview's Background jobs panel.</summary>
public class AdminJobControlTests
{
    private static async Task<JobStatusRow?> RowAsync(SiteFactory f, string job) =>
        (await f.Services.GetRequiredService<JobStatus>().AllAsync()).SingleOrDefault(r => r.Job == job);

    private static Task<IReadOnlyList<AuditEntry>> Audit(SiteFactory f, string action) =>
        f.Services.GetRequiredService<AuditLog>().SearchAsync(new AuditQuery(Action: action), KeysetRequest.FirstPage(50)).ContinueWith(t => t.Result.Rows);

    private static async Task<SiteFactory> FactoryAsync()
    {
        var f = new SiteFactory();
        await f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM job_status");
        return f;
    }

    private static string Row(string html, string job)
    {
        var start = html.IndexOf($"data-job=\"{job}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"row {job} is missing");
        return html[start..html.IndexOf("</li>", start, StringComparison.Ordinal)];
    }

    // ------------------------------------------------------- a job with a switch --

    [Fact]
    public async Task Owner_pauses_then_resumes_the_crawler_through_its_own_switch_and_each_click_is_audited()
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);

        var paused = await owner.PostFormAsync("/admin", "/admin/jobs/crawler/pause", []);

        Assert.Equal(HttpStatusCode.Redirect, paused.StatusCode);
        Assert.Equal("/admin?done=job-paused", paused.Headers.Location!.OriginalString);
        Assert.False((await settings.GetAsync()).CrawlerEnabled); // the same switch as the crawler's own page
        Assert.Equal(JobState.Paused, (await RowAsync(f, JobNames.Crawler))!.State); // shown at once, not at the next tick
        Assert.Equal(0, await f.Services.GetRequiredService<CrawlerJob>().RunOnceAsync(DateTimeOffset.UtcNow, default)); // and it skips its run
        var html = await (await owner.GetAsync("/admin?done=job-paused")).Content.ReadAsStringAsync();
        var row = Row(html, "crawler");
        Assert.Contains("data-state=\"Paused\"", row);
        Assert.Contains("Paused (owner)", row);
        Assert.Contains("data-job-resume=\"crawler\"", row);
        Assert.DoesNotContain("data-job-pause=", row);
        Assert.Contains("data-admin-done=\"job-paused\"", html);

        var resumed = await owner.PostFormAsync("/admin", "/admin/jobs/crawler/resume", []);

        Assert.Equal("/admin?done=job-resumed", resumed.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).CrawlerEnabled);
        Assert.Equal(JobState.Idle, (await RowAsync(f, JobNames.Crawler))!.State);

        var rows = await Audit(f, "admin.overview.");
        Assert.Equal(2, rows.Count);
        Assert.Equal("done:job-resumed", rows[0].Outcome); // newest first
        Assert.Equal("done:job-paused", rows[1].Outcome);
        Assert.All(rows, r => Assert.Contains("job=crawler", r.Target));
    }

    [Fact]
    public async Task Gift_code_fetching_is_driven_through_its_own_switch()
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var owner = await AdminSession.SignedInAsync(f);

        await owner.PostFormAsync("/admin", "/admin/jobs/gift-codes/pause", []);
        Assert.False((await settings.GetAsync()).GiftCodeCheckEnabled);
        Assert.Equal(JobState.Paused, (await RowAsync(f, JobNames.GiftCodes))!.State);

        await owner.PostFormAsync("/admin", "/admin/jobs/gift-codes/resume", []);
        Assert.True((await settings.GetAsync()).GiftCodeCheckEnabled);
    }

    [Fact]
    public async Task Auto_redeem_uses_the_same_owner_pause_as_its_own_page()
    {
        using var f = await FactoryAsync();
        var redeem = f.Services.GetRequiredService<GiftRedeemService>();
        var owner = await AdminSession.SignedInAsync(f);

        await owner.PostFormAsync("/admin", "/admin/jobs/gift-redeem/pause", []);

        var state = await redeem.StateAsync();
        Assert.Equal(GiftRedeemService.PauseOwner, state.PauseReason);
        Assert.True(state.IsPaused(DateTime.UtcNow));
        Assert.Equal(JobState.Paused, (await RowAsync(f, JobNames.GiftRedeem))!.State);
        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();
        Assert.Contains("Paused (owner)", Row(html, "gift-redeem"));

        await owner.PostFormAsync("/admin", "/admin/jobs/gift-redeem/resume", []);
        Assert.Null((await redeem.StateAsync()).PauseReason);
    }

    [Fact]
    public async Task A_captcha_pause_of_auto_redeem_is_not_labelled_as_the_owner_but_can_be_resumed()
    {
        using var f = await FactoryAsync();
        var redeem = f.Services.GetRequiredService<GiftRedeemService>();
        await redeem.PauseAsync(GiftRedeemService.PauseCaptcha, null);
        await f.Services.GetRequiredService<JobStatus>().SetStateAsync(JobNames.GiftRedeem, JobState.Paused, null, null);
        var owner = await AdminSession.SignedInAsync(f);

        var row = Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "gift-redeem");

        Assert.DoesNotContain("Paused (owner)", row);
        Assert.Contains("data-job-resume=\"gift-redeem\"", row);
    }

    // ------------------------------------------------------ a job without a switch --

    [Fact]
    public async Task Roster_sync_pause_sets_its_own_setting_skips_scheduled_runs_and_resume_restores_them()
    {
        using var env = new RedeemEnv();
        await env.Configure(s => s with { GiftRedeemSyncAlliances = ["1241/NAM"], GiftRedeemSyncHours = 24 });
        var owner = await AdminSession.SignedInAsync(env.Site);
        var status = env.Get<JobStatus>();
        var settings = env.Get<ISiteSettingsService>();

        var res = await owner.PostFormAsync("/admin", "/admin/jobs/roster-sync/pause", []);

        Assert.Equal("/admin?done=job-paused", res.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).RosterSyncPaused);
        Assert.Equal(JobState.Paused, (await status.AllAsync()).Single(r => r.Job == JobNames.RosterSync).State);
        Assert.Contains("Paused (owner)", await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync());

        // The scheduled run is skipped: nothing is fetched and no sync is marked.
        Assert.False(await env.NewRosterSync(status).SyncIfDueAsync(CancellationToken.None));
        Assert.Null((await env.Queue.StateAsync()).LastSyncUtc);
        Assert.Equal(JobState.Paused, (await status.AllAsync()).Single(r => r.Job == JobNames.RosterSync).State);
        var row = Assert.Single(await Audit(env.Site, "admin.overview.pause-job"));
        Assert.Contains("job=roster-sync", row.Target);

        await owner.PostFormAsync("/admin", "/admin/jobs/roster-sync/resume", []);
        Assert.False((await settings.GetAsync()).RosterSyncPaused);
        Assert.Equal(JobState.Idle, (await status.AllAsync()).Single(r => r.Job == JobNames.RosterSync).State);
        Assert.Single(await Audit(env.Site, "admin.overview.resume-job"));
    }

    private static List<KeyValuePair<string, string>> RedeemForm(SiteSettings defaults, params (string Key, string Value)[] extra)
    {
        var fields = new Dictionary<string, string>
        {
            ["enabled"] = "true",
            ["perMinute"] = "20",
            ["maxRetries"] = "2",
            ["retryDelayMinutes"] = "5",
            ["pauseAfterInvalid"] = "4",
            ["whoMayRegister"] = "HomeKingdom",
            ["allianceTags"] = "AC2, nam",
            ["syncHours"] = "12",
            ["endpoint"] = defaults.GiftRedeemEndpoint,
            ["signingKey"] = defaults.GiftRedeemSigningKey,
            ["recaptchaMinScore"] = "0.5",
        };
        return fields.Concat(extra.Select(e => new KeyValuePair<string, string>(e.Key, e.Value))).ToList();
    }

    [Fact]
    public async Task The_settings_form_checkbox_and_its_hidden_twin_save_the_roster_pause_and_unticking_clears_it()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var settings = env.Get<ISiteSettingsService>();
        var defaults = await settings.GetAsync();
        var html = await (await owner.GetAsync("/admin/gift-redeem/limits")).Content.ReadAsStringAsync();
        Assert.Contains("data-roster-sync-paused", html);

        // Ticked: the browser sends the checkbox (true) and then the hidden field (false).
        var res = await owner.PostFormPairsAsync(
            "/admin/gift-redeem/limits",
            "/admin/gift-redeem/limits",
            RedeemForm(defaults, ("rosterSyncPaused", "true"), ("rosterSyncPaused", "false"))
        );
        Assert.Equal("/admin/gift-redeem/limits?done=saved", res.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).RosterSyncPaused);

        html = await (await owner.GetAsync("/admin/gift-redeem/limits")).Content.ReadAsStringAsync();
        // The switch component writes its attributes in alphabetical order, so "checked" comes before the id: read the whole tag.
        var at = html.IndexOf("id=\"gr-sync-paused\"", StringComparison.Ordinal);
        var tagStart = html.LastIndexOf("<input", at, StringComparison.Ordinal);
        Assert.Contains("checked", html[tagStart..html.IndexOf('>', at)]);

        // Unticked: only the hidden field arrives.
        await owner.PostFormPairsAsync(
            "/admin/gift-redeem/limits",
            "/admin/gift-redeem/limits",
            RedeemForm(defaults, ("rosterSyncPaused", "false"))
        );
        Assert.False((await settings.GetAsync()).RosterSyncPaused);
    }

    [Fact]
    public async Task A_settings_form_without_the_roster_pause_field_keeps_the_stored_value()
    {
        using var env = new RedeemEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var settings = env.Get<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RosterSyncPaused = true });

        var res = await owner.PostFormPairsAsync("/admin/gift-redeem/limits", "/admin/gift-redeem/limits", RedeemForm(await settings.GetAsync()));

        Assert.Equal("/admin/gift-redeem/limits?done=saved", res.Headers.Location!.OriginalString);
        Assert.True((await settings.GetAsync()).RosterSyncPaused);
    }

    // ------------------------------------------------- Off is honest, Paused is the owner's --

    [Fact]
    public async Task A_fresh_install_shows_the_crawler_off_not_paused_by_the_owner_and_offers_to_turn_it_on()
    {
        using var f = await FactoryAsync();
        var owner = await AdminSession.SignedInAsync(f);
        Assert.False((await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).CrawlerEnabled);

        await f.Services.GetRequiredService<CrawlerJob>().RunOnceAsync(DateTimeOffset.UtcNow, default);

        var row = Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "crawler");
        Assert.Contains("data-state=\"Off\"", row);
        Assert.DoesNotContain("Paused (owner)", row);
        Assert.Contains("data-job-turn-on=\"crawler\"", row);
        Assert.Contains("aria-label=\"Turn on Crawler\"", row);
        // Turning the crawler on spends API quota, so it asks first; the confirm button names the job and holds its visible text.
        Assert.Contains("<details", row);
        Assert.Contains("aria-label=\"Yes, turn on Crawler\"", row);
        Assert.DoesNotContain("data-job-pause=", row);
    }

    [Fact]
    public async Task A_panel_pause_survives_the_jobs_next_tick_with_the_switch_off_and_resume_replaces_it()
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);
        var crawler = f.Services.GetRequiredService<CrawlerJob>();

        await owner.PostFormAsync("/admin", "/admin/jobs/crawler/pause", []);
        await crawler.RunOnceAsync(DateTimeOffset.UtcNow, default); // the tick sees the switch off

        Assert.Equal(JobState.Paused, (await RowAsync(f, JobNames.Crawler))!.State);
        Assert.Contains("Paused (owner)", Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "crawler"));

        await owner.PostFormAsync("/admin", "/admin/jobs/crawler/resume", []);
        Assert.NotEqual(JobState.Paused, (await RowAsync(f, JobNames.Crawler))!.State);

        // Switched off on the crawler's own page afterwards: the tick reports Off, not Paused.
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = false });
        await crawler.RunOnceAsync(DateTimeOffset.UtcNow, default);
        Assert.Equal(JobState.Off, (await RowAsync(f, JobNames.Crawler))!.State);
    }

    [Fact]
    public async Task A_paused_auto_redeem_row_with_no_known_reason_reads_plain_paused()
    {
        using var f = await FactoryAsync();
        await f.Services.GetRequiredService<JobStatus>().SetStateAsync(JobNames.GiftRedeem, JobState.Paused, null, null);
        var owner = await AdminSession.SignedInAsync(f);

        var row = Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "gift-redeem");

        Assert.Contains("data-state=\"Paused\"", row);
        Assert.DoesNotContain("Paused (owner)", row);
    }

    // ------------------------------------------------------------- the rebuild --

    [Fact]
    public async Task Search_rebuild_cannot_be_paused_and_shows_Stop_only_while_it_runs()
    {
        using var f = await FactoryAsync();
        var owner = await AdminSession.SignedInAsync(f);
        var status = f.Services.GetRequiredService<JobStatus>();

        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostFormAsync("/admin", "/admin/jobs/search-rebuild/pause", [])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostFormAsync("/admin", "/admin/jobs/search-rebuild/resume", [])).StatusCode);
        Assert.Null(await RowAsync(f, JobNames.SearchRebuild));

        await status.SucceededAsync(JobNames.SearchRebuild, null, null);
        var idle = Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "search-rebuild");
        Assert.DoesNotContain("data-job-stop", idle);
        Assert.DoesNotContain("data-job-pause", idle);
        Assert.DoesNotContain("data-job-resume", idle);

        await status.StartedAsync(JobNames.SearchRebuild);
        var running = Row(await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync(), "search-rebuild");
        Assert.Contains("data-job-stop=\"search-rebuild\"", running);
        Assert.Contains("action=\"/admin/crawler/rebuild-search/stop\"", running);
        Assert.Contains("aria-label=\"Stop Search rebuild\"", running);
        Assert.Contains("name=\"__RequestVerificationToken\"", running);
        // Stop ends an hours-long rebuild at once, so it asks first, like the crawler page's Stop.
        Assert.True(RenderedForm.One(running, "/admin/crawler/rebuild-search/stop").InsideConfirm);
    }

    // ---------------------------------------------------------------- the rules --

    [Theory]
    [InlineData("nope")]
    [InlineData("CRAWLER")]
    [InlineData("search-rebuild")]
    [InlineData("crawler%2F..%2Fx")]
    public async Task An_unknown_job_name_is_a_404_and_writes_nothing(string job)
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        var before = await settings.GetAsync();
        var owner = await AdminSession.SignedInAsync(f);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostFormAsync("/admin", $"/admin/jobs/{job}/pause", [])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostFormAsync("/admin", $"/admin/jobs/{job}/resume", [])).StatusCode);

        Assert.Equal(before, await settings.GetAsync());
        // The hosted jobs may report their own rows; the rejected name must not have one.
        Assert.DoesNotContain(await f.Services.GetRequiredService<JobStatus>().AllAsync(), r => r.Job.Equals(job, StringComparison.OrdinalIgnoreCase));
        Assert.Null((await f.Services.GetRequiredService<GiftRedeemService>().StateAsync()).PauseReason);
    }

    [Fact]
    public async Task A_request_without_the_antiforgery_token_is_rejected_and_changes_nothing()
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostWithoutTokenAsync("/admin/jobs/crawler/pause");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await settings.GetAsync()).CrawlerEnabled);
        Assert.NotEqual(JobState.Paused, (await RowAsync(f, JobNames.Crawler))?.State);
    }

    [Fact]
    public async Task A_get_never_changes_anything()
    {
        using var f = await FactoryAsync();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/jobs/crawler/pause");

        Assert.True(res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        Assert.True((await settings.GetAsync()).CrawlerEnabled);
    }

    [Fact]
    public async Task A_signed_in_user_who_is_not_the_owner_gets_the_owner_only_response_and_nothing_changes()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        var boss = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "boss", name: "Boss"));
        await boss.PostFormAsync("/admin/claim", "/admin/claim", new() { ["password"] = AdminSession.OwnerPassword });

        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostFormAsync("/account", "/admin/jobs/crawler/pause")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostFormAsync("/account", "/admin/jobs/gift-redeem/pause")).StatusCode);

        Assert.True((await settings.GetAsync()).CrawlerEnabled);
        Assert.Null((await f.Services.GetRequiredService<GiftRedeemService>().StateAsync()).PauseReason);
    }

    [Fact]
    public async Task Every_pause_and_resume_button_names_its_job()
    {
        using var f = await FactoryAsync();
        var owner = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { CrawlerEnabled = true });
        await owner.PostFormAsync("/admin", "/admin/jobs/gift-codes/pause", []);

        var html = await (await owner.GetAsync("/admin")).Content.ReadAsStringAsync();

        Assert.Contains("aria-label=\"Pause Crawler\"", Row(html, "crawler"));
        Assert.Contains("aria-label=\"Resume Gift code sources\"", Row(html, "gift-codes"));
        Assert.DoesNotContain("<details", Row(html, "gift-codes")); // Resume stays one click
        // The confirm button's accessible name contains its visible text, and every "Open page" link says which job.
        Assert.Contains("aria-label=\"Yes, pause Crawler\"", Row(html, "crawler"));
        Assert.Contains("aria-label=\"Open page (Crawler)\"", Row(html, "crawler"));
        Assert.Contains("aria-label=\"Open page (Gift code sources)\"", Row(html, "gift-codes"));
        // The confirm step is plain markup: the form is inside a details element and carries a token.
        var crawler = Row(html, "crawler");
        Assert.Contains("<details", crawler);
        Assert.Contains("name=\"__RequestVerificationToken\"", crawler);
    }
}
