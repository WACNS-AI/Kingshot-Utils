using Kingshot_Utils.Features.Home;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.GiftCodes.Runs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.GiftCodes;

public class ClaimRunWorkerTests
{
    private const string Gid = "123456789";

    private static async Task<RedeemEnv> WithPlayerAsync()
    {
        var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        return env;
    }

    private static async Task<long> UserAsync(RedeemEnv env, string key) =>
        (await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", key, name: "Run " + key))).UserId!.Value;

    /// <summary>Stores a run for a fresh user over the given codes (ids) and hands it to the site's own worker.</summary>
    private static async Task<long> StartAsync(RedeemEnv env, string user, params long[] codeIds)
    {
        var codes = new List<(long, string)>();
        foreach (var id in codeIds)
            codes.Add((id, (await env.Codes.GetAsync(id))!.Code));
        var runId = (await env.Get<ClaimRunStore>().TryStartAsync(await UserAsync(env, user), Gid, codes, false, CancellationToken.None))!.Value;
        Assert.True(env.Get<ClaimRunWorker>().Enqueue(runId));
        return runId;
    }

    private static async Task<ClaimRun> FinishedAsync(RedeemEnv env, long runId)
    {
        var store = env.Get<ClaimRunStore>();
        Assert.True(await Eventually.UntilAsync(async () => !(await store.GetAsync(runId, CancellationToken.None))!.Active));
        return (await store.GetAsync(runId, CancellationToken.None))!;
    }

    [Fact]
    public async Task A_run_redeems_its_codes_in_order_and_finishes()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var c = await env.PublishAsync("CCC333");

        var run = await FinishedAsync(env, await StartAsync(env, "a", b, a, c));

        Assert.Equal("done", run.Status);
        Assert.Equal(["BBB222", "AAA111", "CCC333"], env.Game.Calls.Select(x => x.Code));
        Assert.All(run.Codes, x => Assert.Equal("Success", x.Result));
        Assert.Equal(new ClaimAllResult(3, 0, 0, ClaimStop.None), run.Totals);
    }

    [Fact]
    public async Task The_first_code_starts_without_waiting_for_any_tick()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };

        var runId = await StartAsync(env, "a", a);
        try
        {
            await started.Task.WaitAsync(Eventually.Cap); // the clock was never advanced
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.Equal("done", (await FinishedAsync(env, runId)).Status);
        Assert.Equal(RedeemEnv.T0, env.Clock.GetUtcNow());
    }

    [Fact]
    public async Task Paused_stops_the_run_after_the_current_code()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var c = await env.PublishAsync("CCC333");
        env.Game.OnCall = () => env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null); // the owner pauses during the first code

        var run = await FinishedAsync(env, await StartAsync(env, "a", a, b, c));

        Assert.Equal(ClaimStop.Paused, run.Stop);
        Assert.Equal(["Success", "Skipped", "Skipped"], run.Codes.Select(x => x.Result));
        Assert.Single(env.Game.Calls);
        Assert.True((await env.Queue.StateAsync()).IsPaused(env.Clock.GetUtcNow().UtcDateTime)); // the run did not resume it
    }

    [Fact]
    public async Task Postponed_stops_the_run()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };

        var background = env.NewJob().RunBatchAsync(CancellationToken.None); // the queue is busy with this player
        try
        {
            await started.Task.WaitAsync(Eventually.Cap);
            var run = await FinishedAsync(env, await StartAsync(env, "a", a));

            Assert.Equal(ClaimStop.Postponed, run.Stop);
            Assert.Equal(["Skipped"], run.Codes.Select(x => x.Result));
            Assert.Single(env.Game.Calls);
        }
        finally
        {
            release.TrySetResult();
            await background.WaitAsync(Eventually.Cap);
        }
    }

    [Fact]
    public async Task A_code_that_is_no_longer_active_is_skipped_and_the_run_goes_on()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        await env.Codes.EndAsync(a);

        var run = await FinishedAsync(env, await StartAsync(env, "a", a, b));

        Assert.Equal(["Skipped", "Success"], run.Codes.Select(x => x.Result));
        Assert.Equal(ClaimStop.None, run.Stop);
        Assert.Equal(new ClaimAllResult(1, 0, 0, ClaimStop.None), run.Totals);
    }

    [Fact]
    public async Task A_throwing_code_is_marked_failed_and_the_run_goes_on()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var first = true;
        env.Game.OnCall = () => first && !(first = false) ? throw new InvalidOperationException("boom") : Task.CompletedTask;

        var run = await FinishedAsync(env, await StartAsync(env, "a", a, b));

        Assert.Equal("done", run.Status);
        Assert.Equal(["Failed", "Success"], run.Codes.Select(x => x.Result));
        Assert.Equal(2, env.Game.Calls.Count);
    }

    [Fact]
    public async Task Runs_left_active_by_a_restart_are_interrupted_on_start()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var left = (await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
        var restarted = new ClaimRunWorker(store, env.Get<IServiceScopeFactory>(), env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(), env.Clock, NullLogger<ClaimRunWorker>.Instance);

        await restarted.StartAsync(CancellationToken.None);
        try
        {
            var run = (await store.GetAsync(left, CancellationToken.None))!;
            Assert.Equal("interrupted", run.Status); // already so when start-up returns, before any run is taken
            Assert.Equal([null], run.Codes.Select(x => x.Result));
            Assert.NotNull(await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None));
        }
        finally
        {
            await restarted.StopAsync(CancellationToken.None);
        }

        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Shutdown_mid_run_leaves_the_run_active()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = env.Get<ClaimRunStore>();
        var worker = new ClaimRunWorker(store, env.Get<IServiceScopeFactory>(), env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(), env.Clock, NullLogger<ClaimRunWorker>.Instance);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };
        await worker.StartAsync(CancellationToken.None); // a run stored before start-up would be marked interrupted
        var runId = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
        worker.Enqueue(runId);
        await started.Task.WaitAsync(Eventually.Cap);

        var stopping = worker.StopAsync(CancellationToken.None); // the host's token is cancelled while the code is in flight
        release.TrySetResult();
        await stopping.WaitAsync(Eventually.Cap);

        Assert.True((await store.GetAsync(runId, CancellationToken.None))!.Active);
    }

    [Fact]
    public async Task One_worker_setting_holds_a_second_run_until_the_first_is_done()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        await env.Configure(s => s with { ClaimRunWorkers = 1 });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };

        var first = await StartAsync(env, "a", a);
        await started.Task.WaitAsync(Eventually.Cap);
        var second = await StartAsync(env, "b", a);
        Assert.Equal("queued", (await env.Get<ClaimRunStore>().GetAsync(second, CancellationToken.None))!.Status);

        release.TrySetResult();
        Assert.Equal("done", (await FinishedAsync(env, first)).Status);
        Assert.Equal("done", (await FinishedAsync(env, second)).Status);
    }

    /// <summary>A store whose finish and result writes fail the first N times they are tried.</summary>
    private sealed class FlakyStore(Kingshot_Utils.Data.IMySqlDb db, TimeProvider time) : ClaimRunStore(db, time)
    {
        public int FinishFailures;
        public int ResultFailures;
        public int FinishCalls;

        public override Task FinishAsync(long runId, ClaimStop stop, CancellationToken ct)
        {
            Interlocked.Increment(ref FinishCalls);
            if (Interlocked.Decrement(ref FinishFailures) >= 0)
                throw new InvalidOperationException("finish failed");
            return base.FinishAsync(runId, stop, ct);
        }

        public override Task SetResultAsync(long runId, int position, string result, CancellationToken ct)
        {
            if (Interlocked.Decrement(ref ResultFailures) >= 0)
                throw new InvalidOperationException("result failed");
            return base.SetResultAsync(runId, position, result, ct);
        }
    }

    /// <summary>Starts a worker over a flaky store, runs one code through it, and moves the fake clock until the run is done.</summary>
    private static async Task<(ClaimRun Run, FlakyStore Store, long User)> RunWithFlakyStoreAsync(
        RedeemEnv env,
        int finishFailures,
        int resultFailures,
        TimeSpan step
    )
    {
        var a = await env.PublishAsync("AAA111");
        var store = new FlakyStore(env.Get<Kingshot_Utils.Data.IMySqlDb>(), env.Clock) { FinishFailures = finishFailures, ResultFailures = resultFailures };
        var worker = new ClaimRunWorker(store, env.Get<IServiceScopeFactory>(), env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(), env.Clock, NullLogger<ClaimRunWorker>.Instance);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var user = await UserAsync(env, "a");
            var runId = (await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
            worker.Enqueue(runId);
            Assert.True(
                await Eventually.UntilAsync(async () =>
                {
                    env.Clock.Advance(step); // retry waits and the periodic tick both run on this clock
                    return !(await store.GetAsync(runId, CancellationToken.None))!.Active;
                })
            );
            return ((await store.GetAsync(runId, CancellationToken.None))!, store, user);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_finish_that_fails_twice_is_retried_and_the_user_is_free_again()
    {
        using var env = await WithPlayerAsync();

        var (run, store, user) = await RunWithFlakyStoreAsync(env, finishFailures: 2, resultFailures: 0, TimeSpan.FromSeconds(1));

        Assert.Equal("done", run.Status);
        Assert.Equal(3, store.FinishCalls);
        Assert.NotNull(await store.TryStartAsync(user, Gid, [(run.Codes[0].CodeId, "AAA111")], false, CancellationToken.None));
    }

    [Fact]
    public async Task A_finish_that_keeps_failing_is_tried_again_after_thirty_seconds_not_an_hour()
    {
        using var env = await WithPlayerAsync();

        var (run, store, _) = await RunWithFlakyStoreAsync(env, finishFailures: 5, resultFailures: 0, TimeSpan.FromSeconds(30));

        Assert.Equal("done", run.Status);
        Assert.True(store.FinishCalls >= 6); // five tries with waits in between, then the owed tick
        Assert.True(env.Clock.GetUtcNow() - RedeemEnv.T0 < ClaimRunWorker.PruneEvery); // well before the hourly prune
    }

    [Fact]
    public async Task A_failing_result_write_does_not_stop_the_run()
    {
        using var env = await WithPlayerAsync();

        var (run, _, _) = await RunWithFlakyStoreAsync(env, finishFailures: 0, resultFailures: 2, TimeSpan.FromSeconds(1));

        Assert.Equal("done", run.Status);
        Assert.Single(env.Game.Calls);
    }
}
