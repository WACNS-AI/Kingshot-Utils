using System.Net;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.GiftCodes;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Jobs;

/// <summary>
/// What each background job writes to <c>job_status</c> after a normal run, a failing run and when switched off or paused.
/// The crawler's and the search rebuild's tests sit with their other tests.
/// </summary>
public class JobsReportStatusTests
{
    private static async Task<JobStatusRow> RowAsync(JobStatus status, string job) => (await status.AllAsync()).Single(r => r.Job == job);

    // ------------------------------------------------------------------ gift-codes --

    [Fact]
    public async Task Gift_code_check_reports_success_and_when_the_next_one_is_due()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        var status = env.Get<JobStatus>();

        Assert.True(await env.NewJob(status).TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftCodes);
        Assert.Equal(JobState.Idle, row.State);
        Assert.Equal(GiftCodeEnv.T0, row.LastSuccessUtc);
        Assert.Equal(GiftCodeEnv.T0.AddMinutes(60), row.NextRunUtc); // the default interval is 60 minutes
        Assert.Null(row.LastError);
    }

    [Fact]
    public async Task Gift_code_check_reports_failed_when_every_source_fails_and_a_quiet_tick_keeps_that()
    {
        using var env = new GiftCodeEnv(); // nothing is served: every source fails
        foreach (var url in new[] { GiftCodeEnv.KingshotNet, GiftCodeEnv.PocketGamer, GiftCodeEnv.Beebom, GiftCodeEnv.KingshotOptimizer, GiftCodeEnv.KingshotNetApi })
            env.Web.On(url, HttpStatusCode.InternalServerError, "<html>Oops</html>");
        var status = env.Get<JobStatus>();
        var job = env.NewJob(status);

        Assert.True(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftCodes);
        Assert.Equal(JobState.Failed, row.State);
        Assert.False(string.IsNullOrWhiteSpace(row.LastError));
        Assert.Null(row.LastSuccessUtc);

        // The next one-minute tick has nothing to check yet: it must not hide the failure.
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        var quiet = await RowAsync(status, JobNames.GiftCodes);
        Assert.Equal(JobState.Failed, quiet.State);
        Assert.Equal(row.LastError, quiet.LastError);
        Assert.Equal(env.Clock.GetUtcNow(), quiet.UpdatedUtc);
        Assert.Equal(GiftCodeEnv.T0.AddMinutes(60), quiet.NextRunUtc);
    }

    [Fact]
    public async Task Gift_code_check_stays_failed_while_every_source_is_unavailable_and_held_back()
    {
        using var env = new GiftCodeEnv(); // every source refuses automated fetching, so each becomes unavailable
        foreach (var url in new[] { GiftCodeEnv.KingshotNet, GiftCodeEnv.PocketGamer, GiftCodeEnv.Beebom, GiftCodeEnv.KingshotOptimizer, GiftCodeEnv.KingshotNetApi })
            env.Web.On(url, HttpStatusCode.Forbidden, "<html>Forbidden</html>");
        var status = env.Get<JobStatus>();
        var job = env.NewJob(status);

        Assert.True(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));
        Assert.Equal(JobState.Failed, (await RowAsync(status, JobNames.GiftCodes)).State);

        // The next scheduled run fetches nothing (retries are held back): that is not a recovery.
        env.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True(await job.TickAsync(env.Clock.GetUtcNow(), CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftCodes);
        Assert.Equal(JobState.Failed, row.State);
        Assert.Null(row.LastSuccessUtc);
        Assert.False(string.IsNullOrWhiteSpace(row.LastError));
    }

    [Fact]
    public async Task Gift_code_check_reports_off_when_switched_off()
    {
        using var env = new GiftCodeEnv().ServeDefaults();
        await env.Configure(s => s with { GiftCodeCheckEnabled = false });
        var status = env.Get<JobStatus>();

        await env.NewJob(status).TickAsync(env.Clock.GetUtcNow(), CancellationToken.None);

        Assert.Equal(JobState.Off, (await RowAsync(status, JobNames.GiftCodes)).State);
    }

    // ------------------------------------------------------------------ gift-redeem --

    private const string Gid = "123456789";

    private static async Task<RedeemEnv> WithQueuedCodeAsync()
    {
        var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        await env.PublishAsync("VIP777");
        return env;
    }

    [Fact]
    public async Task Redemption_reports_idle_after_a_batch_with_the_queue_left()
    {
        using var env = await WithQueuedCodeAsync();
        await env.PublishAsync("VIP888");
        var status = env.Get<JobStatus>();

        Assert.Equal(2, await env.NewJob(status).RunBatchAsync(CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftRedeem);
        Assert.Equal(JobState.Idle, row.State);
        Assert.Equal(RedeemEnv.T0, row.LastSuccessUtc);
        Assert.Equal(RedeemEnv.T0 + GiftCodeRedeemJob.Tick, row.NextRunUtc);
        Assert.Equal(0, row.Backlog);
    }

    [Fact]
    public async Task Redemption_reports_the_backlog_of_queued_redemptions_while_paused_by_the_owner()
    {
        using var env = await WithQueuedCodeAsync();
        await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null);
        var status = env.Get<JobStatus>();

        Assert.Equal(0, await env.NewJob(status).RunBatchAsync(CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftRedeem);
        Assert.Equal(JobState.Paused, row.State);
        Assert.Equal(1, row.Backlog);
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Redemption_reports_paused_when_a_captcha_stops_the_batch()
    {
        using var env = await WithQueuedCodeAsync();
        env.Game.Default = new RedeemAnswer(RedeemOutcome.NeedsManual, "CAPTCHA_CHECK_TOO_FREQUENT");
        var status = env.Get<JobStatus>();

        await env.NewJob(status).RunBatchAsync(CancellationToken.None);

        var row = await RowAsync(status, JobNames.GiftRedeem);
        Assert.Equal(JobState.Paused, row.State);
        Assert.Equal(RedeemEnv.T0, row.LastSuccessUtc); // the batch itself ran fine
    }

    [Fact]
    public async Task Redemption_reports_off_when_switched_off_and_idle_when_nothing_is_queued()
    {
        using var env = new RedeemEnv();
        var status = env.Get<JobStatus>();

        await env.NewJob(status).RunBatchAsync(CancellationToken.None);
        Assert.Equal(JobState.Idle, (await RowAsync(status, JobNames.GiftRedeem)).State);

        await env.Configure(s => s with { GiftRedeemEnabled = false });
        await env.NewJob(status).RunBatchAsync(CancellationToken.None);
        Assert.Equal(JobState.Off, (await RowAsync(status, JobNames.GiftRedeem)).State);
    }

    [Fact]
    public async Task Redemption_reports_failed_and_rethrows_when_the_queue_cannot_be_read_and_a_quiet_tick_keeps_that()
    {
        // The game service's own errors are answered as a failed attempt by the queue (the job is unchanged), so the
        // failure here is the queue breaking: reading the due rows.
        using var env = await WithQueuedCodeAsync();
        var broken = new FaultyMySqlDb(env.Db, sql => sql.Contains("ORDER BY r.next_attempt_utc", StringComparison.Ordinal));
        var queue = new GiftRedeemService(
            broken,
            env.Get<IGiftCodeRedeemer>(),
            env.Get<IRedeemExits>(),
            env.Get<GiftCodeStore>(),
            env.Get<IMightPulseClient>(),
            env.Get<Kingshot_Utils.Features.Privacy.IPlayerPrivacy>(),
            env.Get<Kingshot_Utils.Features.Eligibility.IEligibility>(),
            env.Get<ISiteSettingsService>(),
            env.Clock
        );
        var status = env.Get<JobStatus>();
        var job = new GiftCodeRedeemJob(queue, env.Get<IRedeemExits>(), env.Get<ISiteSettingsService>(), env.Clock, jobStatus: status);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.RunBatchAsync(CancellationToken.None));

        var row = await RowAsync(status, JobNames.GiftRedeem);
        Assert.Equal(JobState.Failed, row.State);
        Assert.Contains("the database went away", row.LastError);
        Assert.Null(row.LastSuccessUtc);

        // Nothing due on the next tick: the failure stays until a batch succeeds.
        broken.Broken = false;
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET next_attempt_utc = next_attempt_utc + INTERVAL 1 DAY");
        env.Clock.Advance(GiftCodeRedeemJob.Tick);
        Assert.Equal(0, await job.RunBatchAsync(CancellationToken.None));
        Assert.Equal(JobState.Failed, (await RowAsync(status, JobNames.GiftRedeem)).State);
    }

    [Fact]
    public async Task Two_workers_never_process_the_same_queued_redemption()
    {
        using var env = await WithQueuedCodeAsync();
        var due = Assert.Single(await env.Queue.DueAsync(10));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };

        // The first worker (one node) claims the row and is held inside the game call; a second one (a restart, a retry
        // or another node) that was handed the same due row meanwhile must find the claim taken.
        var first = env.Queue.ProcessAsync(due);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var second = await env.Queue.ProcessAsync(due);
        Assert.Null(second);
        Assert.Empty(await env.Queue.DueAsync(10)); // and it is not due again while claimed

        release.SetResult();
        Assert.Equal(RedeemOutcome.Success, await first.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Single(env.Game.Calls);
        Assert.Equal("success", await env.StatusAsync(due.CodeId, Gid));
    }

    // ------------------------------------------------------------------ roster-sync --

    [Fact]
    public async Task Roster_sync_reports_success_then_idle_with_the_next_due_time()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        await env.Configure(s => s with { GiftRedeemSyncAlliances = ["1241/NAM"], GiftRedeemSyncHours = 24 });
        var status = env.Get<JobStatus>();
        var sync = env.NewRosterSync(status);

        Assert.True(await sync.SyncIfDueAsync(CancellationToken.None));
        var done = await RowAsync(status, JobNames.RosterSync);
        Assert.Equal(JobState.Idle, done.State);
        Assert.Equal(RedeemEnv.T0, done.LastSuccessUtc);
        Assert.Equal(RedeemEnv.T0.AddHours(24), done.NextRunUtc);

        env.Clock.Advance(TimeSpan.FromHours(1));
        Assert.False(await sync.SyncIfDueAsync(CancellationToken.None));
        var quiet = await RowAsync(status, JobNames.RosterSync);
        Assert.Equal(JobState.Idle, quiet.State);
        Assert.Equal(RedeemEnv.T0, quiet.LastSuccessUtc); // a quiet tick only refreshes the heartbeat
        Assert.Equal(env.Clock.GetUtcNow(), quiet.UpdatedUtc);
    }

    [Fact]
    public async Task Roster_sync_reports_failed_when_a_roster_cannot_be_read_and_off_when_no_alliance_is_chosen()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(MightPulseStatus.Unavailable);
        await env.Configure(s => s with { GiftRedeemSyncAlliances = ["1241/NAM"], GiftRedeemSyncHours = 24 });
        var status = env.Get<JobStatus>();
        var sync = env.NewRosterSync(status);

        await sync.SyncIfDueAsync(CancellationToken.None);

        var failed = await RowAsync(status, JobNames.RosterSync);
        Assert.Equal(JobState.Failed, failed.State);
        Assert.Contains("1241/NAM", failed.LastError);

        // A quiet tick before the next sync is due keeps the failure shown.
        env.Clock.Advance(TimeSpan.FromHours(1));
        Assert.False(await sync.SyncIfDueAsync(CancellationToken.None));
        var quiet = await RowAsync(status, JobNames.RosterSync);
        Assert.Equal(JobState.Failed, quiet.State);
        Assert.Equal(failed.LastError, quiet.LastError);
        Assert.Equal(env.Clock.GetUtcNow(), quiet.UpdatedUtc);

        await env.Configure(s => s with { GiftRedeemSyncAlliances = [] });
        await sync.SyncIfDueAsync(CancellationToken.None);
        Assert.Equal(JobState.Off, (await RowAsync(status, JobNames.RosterSync)).State);
    }
}
