using System.Net;
using Kingshot_Utils.Features.GiftCodes;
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
        Assert.Equal(4, run.SourcesChecked);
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
        Assert.Equal("Kingshot.net, Beebom, Kingshot Optimizer", (await env.Codes.FindAsync("VIP777"))!.FoundBy);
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

        // kingshot.net 2 + Pocket Gamer 6 + Beebom 4 + Kingshot Optimizer 3 listings; FORTHEKINGDOM and VIP777 are each
        // listed three times.
        Assert.Equal(11, run.NewCodes);
        Assert.Equal(4, run.DuplicateCodes);
        Assert.Equal(1, run.ExpiredCodes);
        var logged = Assert.Single(await env.Checks.RecentRunsAsync(5));
        Assert.Equal((11, 4, 1, "manual"), (logged.NewCodes, logged.DuplicateCodes, logged.ExpiredCodes, logged.Trigger));
        Assert.Equal(4, logged.Details.Count);
        Assert.NotNull(logged.FinishedUtc);
    }

    [Fact]
    public async Task Disabled_source_is_not_fetched()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Sources.SetEnabledAsync((await env.SourceAsync(Beebom)).Id, false);

        var run = await env.Checks.RunAsync(GiftCodeCheckService.TriggerManual);

        Assert.Equal(0, env.Web.CountFor(Beebom));
        Assert.Equal(3, run.SourcesChecked);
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
}
