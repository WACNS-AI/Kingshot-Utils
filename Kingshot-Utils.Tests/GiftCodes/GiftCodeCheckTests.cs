using System.Net;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using static Kingshot_Utils.Tests.GiftCodes.GiftCodeEnv;

namespace Kingshot_Utils.Tests.GiftCodes;

public class GiftCodeCheckTests
{
    [Fact]
    public async Task Trusted_source_publishes_new_codes()
    {
        using var env = new GiftCodeEnv().ServeDefaults();

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        // Kingshot.net is trusted by default: its two codes publish; the other sources' codes wait for review.
        Assert.Equal(["FORTHEKINGDOM", "VIP777"], (await env.Codes.ActiveAsync()).Select(c => c.Code).Order());
        Assert.Equal(2, env.Published.Count);
        Assert.Equal(5, run.SourcesChecked);
        Assert.Equal(0, run.SourcesFailed);
        var source = await env.SourceAsync(KingshotNet);
        Assert.Equal((SourceState.Ok, 2), (source.State, source.LastFound));
        // The fetcher announced itself honestly.
        Assert.Contains(
            "KingshotUtils",
            env.Web.Requests.First(r => r.RequestUri!.AbsoluteUri == KingshotNet).Headers.UserAgent.ToString()
        );
    }

    [Fact]
    public async Task Untrusted_source_queues_codes()
    {
        using var env = new GiftCodeEnv().ServeDefaults();

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        var pending = (await env.Codes.PendingAsync()).Select(c => c.Code).ToList();
        Assert.Contains("AKeYD8gK8", pending);
        Assert.Contains("Hangul2026", pending);
        Assert.DoesNotContain("VIP777", pending); // VIP777 is published (trusted Kingshot.net), Beebom only adds its name
        Assert.Contains("11OFFICIALSTORE08", pending); // Kingshot Optimizer is not trusted by default
        Assert.Contains("KS27TGS", pending); // nor is the kingshot.net API
        Assert.Equal("Kingshot.net, Beebom, Kingshot Optimizer, kingshot.net API", (await env.Codes.FindAsync("VIP777"))!.FoundBy);
    }

    [Fact]
    public async Task Publish_all_setting_skips_the_queue()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Configure(s => s with { GiftCodeAutoPublishAll = true });

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Empty(await env.Codes.PendingAsync());
        Assert.Contains("AKeYD8gK8", (await env.Codes.ActiveAsync()).Select(c => c.Code));
    }

    [Fact]
    public async Task Forbidden_source_is_marked_unavailable_and_skipped_next_run()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On(Beebom, HttpStatusCode.Forbidden, "<html>Forbidden</html>");

        var first = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);
        Assert.Equal(1, first.SourcesFailed);
        Assert.Equal(SourceState.Unavailable, (await env.SourceAsync(Beebom)).State);

        env.Clock.Advance(TimeSpan.FromHours(1));
        var second = await env.Checks.RunAsync(GiftCodeCheckService.TriggerSchedule);
        Assert.Equal(1, env.Web.CountFor(Beebom)); // not asked again
        Assert.Equal(1, second.SourcesSkipped);
        Assert.Equal("skipped", second.Details.Single(d => d.Name == "Beebom").Outcome);

        // After the retry period it is tried once more.
        env.Clock.Advance(TimeSpan.FromHours(24));
        await env.Checks.RunAsync(GiftCodeCheckService.TriggerSchedule);
        Assert.Equal(2, env.Web.CountFor(Beebom));
    }

    [Fact]
    public async Task Challenge_page_is_unavailable()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On(PocketGamer, HttpStatusCode.OK, "<html><head><title>Just a moment...</title></head><body>cf_chl_opt</body></html>");

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        var source = await env.SourceAsync(PocketGamer);
        Assert.Equal(SourceState.Unavailable, source.State);
        Assert.Contains("anti-bot", source.LastError);
    }

    [Fact]
    public async Task Robots_disallow_marks_unavailable_without_fetching_page()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On("https://kingshot.net/robots.txt", HttpStatusCode.OK, "User-agent: *\nDisallow: /gift-codes\n", "text/plain");

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(0, env.Web.CountFor(KingshotNet));
        Assert.Equal(SourceState.Unavailable, (await env.SourceAsync(KingshotNet)).State);
        Assert.Empty(await env.Codes.ActiveAsync());
    }

    [Fact]
    public async Task Empty_parse_counts_as_failed()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Codes.AddByOwnerAsync("KEEPME01", null);
        env.Web.On(KingshotNet, HttpStatusCode.OK, "<html><body><h1>New layout</h1></body></html>");

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        var source = await env.SourceAsync(KingshotNet);
        Assert.Equal(SourceState.Failed, source.State);
        Assert.Equal("No codes found on the page", source.LastError);
        Assert.Equal(1, run.SourcesFailed);
        Assert.Contains("KEEPME01", (await env.Codes.ActiveAsync()).Select(c => c.Code)); // nothing ended
    }

    [Fact]
    public async Task Server_error_and_timeout_are_failed_not_unavailable()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On(PocketGamer, HttpStatusCode.BadGateway);
        env.Web.Throws(Beebom, new TaskCanceledException("timeout"));

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(SourceState.Failed, (await env.SourceAsync(PocketGamer)).State);
        Assert.Equal(SourceState.Failed, (await env.SourceAsync(Beebom)).State);
    }

    [Fact]
    public async Task Ended_and_rejected_codes_stay_down()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);
        await env.Codes.EndAsync((await env.Codes.FindAsync("VIP777"))!.Id);
        await env.Codes.RejectAsync((await env.Codes.FindAsync("AKeYD8gK8"))!.Id);
        env.Published.Clear();

        var again = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(GiftCodeStatus.Ended, (await env.Codes.FindAsync("VIP777"))!.Status);
        Assert.Equal(GiftCodeStatus.Rejected, (await env.Codes.FindAsync("AKeYD8gK8"))!.Status);
        Assert.Empty(env.Published);
        Assert.Equal(0, again.NewCodes);
    }

    [Fact]
    public async Task Run_log_counts_new_duplicate_expired()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Codes.AddByOwnerAsync("SOON01", T0.UtcDateTime.AddMinutes(30));
        env.Clock.Advance(TimeSpan.FromHours(1));

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        // kingshot.net 2 + Pocket Gamer 6 + Beebom 4 + Kingshot Optimizer 3 + kingshot.net API 3 listings; FORTHEKINGDOM
        // is listed three times and VIP777 four times; the API's KINGSHOTXMAS is long over and never stored.
        Assert.Equal(12, run.NewCodes);
        Assert.Equal(5, run.DuplicateCodes);
        Assert.Equal(1, run.ExpiredCodes);
        var logged = Assert.Single(await env.Checks.RecentRunsAsync(5));
        Assert.Equal((12, 5, 1, "manual"), (logged.NewCodes, logged.DuplicateCodes, logged.ExpiredCodes, logged.Trigger));
        Assert.Equal(5, logged.Details.Count);
        Assert.NotNull(logged.FinishedUtc);
    }

    [Fact]
    public async Task Disabled_source_is_not_fetched()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Sources.SetEnabledAsync((await env.SourceAsync(Beebom)).Id, false);

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(0, env.Web.CountFor(Beebom));
        Assert.Equal(4, run.SourcesChecked);
    }

    [Fact]
    public async Task Job_runs_when_due_and_not_before()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        var job = env.NewJob();

        Assert.True(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        env.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.False(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        env.Clock.Advance(TimeSpan.FromMinutes(31));
        Assert.True(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        Assert.Equal(2, (await env.Checks.RecentRunsAsync(10)).Count);
    }

    [Fact]
    public async Task Job_does_nothing_when_disabled()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Configure(s => s with { GiftCodeCheckEnabled = false });

        Assert.False(await env.NewJob().TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        Assert.Empty(env.Web.Requests);
    }

    [Fact]
    public async Task The_kingshot_net_api_is_seeded_once_untrusted_and_with_the_owners_robots_permission()
    {
        using var env = new GiftCodeEnv();
        var source = Assert.Single(await env.Sources.AllAsync(), s => s.Url == KingshotNetApi);

        Assert.Equal(("kingshot.net API", "kingshot-net-api"), (source.Name, source.Kind));
        Assert.Equal((true, false, true), (source.Enabled, source.Trusted, source.RobotsPermission));
        Assert.Contains("kingshot.net owner", source.RobotsPermissionNote);

        // The migration adds it only when no source uses that address: running its insert again adds nothing.
        var asm = typeof(Kingshot_Utils.Data.MigrationRunner).Assembly;
        var resource = asm.GetManifestResourceNames().Single(n => n.EndsWith("0087_gift_source_kingshot_net_api.sql", StringComparison.Ordinal));
        using var reader = new StreamReader(asm.GetManifestResourceStream(resource)!);
        var sql = await reader.ReadToEndAsync();
        await env.Db.ExecuteAsync(sql[sql.IndexOf("INSERT INTO gift_code_sources", StringComparison.Ordinal)..]);
        Assert.Single(await env.Sources.AllAsync(), s => s.Url == KingshotNetApi);
    }

    [Fact]
    public async Task The_migration_counts_every_existing_expiry_as_the_owners_even_on_a_code_a_source_found()
    {
        using var env = new GiftCodeEnv();
        // Before 0087 the owner could re-add a source's code with a date of their own and origin stayed 'source'.
        var date = T0.UtcDateTime.AddDays(10);
        await env.Db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, expires_utc, first_seen_utc, published_utc, origin, found_by) VALUES "
                + "('READDED1', 'active', @date, @now, @now, 'source', 'Beebom'), ('NODATE01', 'active', NULL, @now, @now, 'source', 'Beebom')",
            new { date, now = T0.UtcDateTime }
        );
        var asm = typeof(Kingshot_Utils.Data.MigrationRunner).Assembly;
        var resource = asm.GetManifestResourceNames().Single(n => n.EndsWith("0087_gift_source_kingshot_net_api.sql", StringComparison.Ordinal));
        using var reader = new StreamReader(asm.GetManifestResourceStream(resource)!);
        var sql = await reader.ReadToEndAsync();
        var backfill = sql[sql.IndexOf("UPDATE gift_codes", StringComparison.Ordinal)..];
        await env.Db.ExecuteAsync(backfill[..(backfill.IndexOf(';') + 1)]);

        await env.Codes.RecordFoundAsync("READDED1", T0.UtcDateTime.AddDays(30), "API", null, publish: true);
        await env.Codes.RecordFoundAsync("NODATE01", T0.UtcDateTime.AddDays(30), "API", null, publish: true);

        Assert.Equal(date, (await env.Codes.FindAsync("READDED1"))!.ExpiresUtc);
        Assert.Equal(T0.UtcDateTime.AddDays(30), (await env.Codes.FindAsync("NODATE01"))!.ExpiresUtc);
    }

    [Fact]
    public async Task A_source_with_robots_permission_is_read_and_the_run_log_says_robots_was_skipped()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On("https://kingshot.net/robots.txt", HttpStatusCode.OK, "User-agent: *\nAllow: /\nDisallow: /api/\n", "text/plain");

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        var detail = run.Details.Single(d => d.Name == "kingshot.net API");
        Assert.Equal(("ok", 3, GiftCodeCheckService.NoteRobotsPermission), (detail.Outcome, detail.Found, detail.Note));
        Assert.Equal(GiftCodeCheckService.NoteRobotsPermission, (await env.Checks.RecentRunsAsync(1))[0].Details.Single(d => d.Name == "kingshot.net API").Note);
        Assert.Equal(SourceState.Ok, (await env.SourceAsync(KingshotNetApi)).State);
        Assert.Equal(GiftCodeStatus.Pending, (await env.Codes.FindAsync("KS27TGS"))!.Status); // untrusted: waits for review
        Assert.Null(run.Details.Single(d => d.Name == "Kingshot.net").Note); // robots was read for the page as usual
    }

    [Fact]
    public async Task Robots_permission_is_per_source_another_source_on_the_same_host_still_obeys_robots()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On("https://kingshot.net/robots.txt", HttpStatusCode.OK, "User-agent: *\nAllow: /\nDisallow: /api/\n", "text/plain");
        const string other = "https://kingshot.net/api/gift-codes?copy=1";
        env.Web.On(other, HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_kingshotnet_api.json"), "application/json");
        await env.Sources.AddAsync("API copy", other, "kingshot-net-api", null, null, trusted: false);

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(SourceState.Unavailable, (await env.SourceAsync(other)).State);
        Assert.Equal(0, env.Web.CountFor(other));
        Assert.Equal(SourceState.Ok, (await env.SourceAsync(KingshotNetApi)).State);
    }

    [Fact]
    public async Task A_wrong_api_shape_is_a_logged_parse_failure_and_the_source_is_never_paused()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        env.Web.On(KingshotNetApi, HttpStatusCode.OK, "{\"status\":\"error\",\"message\":\"maintenance\"}", "application/json");

        var first = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);
        env.Clock.Advance(TimeSpan.FromMinutes(5));
        await env.Checks.RunAsync(GiftCodeCheckService.TriggerSchedule);

        var source = await env.SourceAsync(KingshotNetApi);
        Assert.Equal((SourceState.Failed, true), (source.State, source.Enabled));
        Assert.StartsWith("Unexpected format", source.LastError);
        Assert.Equal("failed", first.Details.Single(d => d.Name == "kingshot.net API").Outcome);
        Assert.Equal(2, env.Web.CountFor(KingshotNetApi)); // tried again on the next run: failures never hold a source back
    }

    [Fact]
    public async Task A_trusted_api_source_updates_a_listed_codes_expiry()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Sources.SetTrustedAsync((await env.SourceAsync(KingshotNetApi)).Id, true);

        await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        // Kingshot.net's page says VIP777 ends on 12/31/2026 (end of that day); the API gives the exact time that day.
        Assert.Equal(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), (await env.Codes.FindAsync("VIP777"))!.ExpiresUtc);
    }
}
