using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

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
        var runId = (
            await env.Get<ClaimRunStore>().TryStartAsync(await UserAsync(env, user), Gid, codes, false, CancellationToken.None)
        )!.Value;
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
    public async Task A_run_whose_lease_has_passed_is_interrupted_on_start_and_a_current_one_is_left_alone()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var left = (await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
        var other = (await store.TryStartAsync(await UserAsync(env, "other"), Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
        env.Clock.Advance(ClaimRunStore.LeaseFor - TimeSpan.FromSeconds(10));
        await store.ExtendLeaseAsync(other, CancellationToken.None); // a healthy node's run, lease renewed
        env.Clock.Advance(TimeSpan.FromSeconds(20)); // the first run's lease has now passed, the other's has not
        var restarted = new ClaimRunWorker(
            store,
            env.Get<IServiceScopeFactory>(),
            env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(),
            env.Clock,
            NullLogger<ClaimRunWorker>.Instance
        );

        await restarted.StartAsync(CancellationToken.None);
        try
        {
            var run = (await store.GetAsync(left, CancellationToken.None))!;
            Assert.Equal("interrupted", run.Status); // already so when start-up returns
            Assert.Equal([null], run.Codes.Select(x => x.Result));
            Assert.True((await store.GetAsync(other, CancellationToken.None))!.Active); // another node's run is left alone
            Assert.NotNull(await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None));
        }
        finally
        {
            await restarted.StopAsync(CancellationToken.None);
        }

        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Another_node_starting_does_not_interrupt_a_run_that_is_going()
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
        var runId = await StartAsync(env, "a", a); // processed by the site's own worker
        await started.Task.WaitAsync(Eventually.Cap);

        var store = env.Get<ClaimRunStore>();
        var other = new ClaimRunWorker(
            store,
            env.Get<IServiceScopeFactory>(),
            env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(),
            env.Clock,
            NullLogger<ClaimRunWorker>.Instance
        );
        await other.StartAsync(CancellationToken.None);
        try
        {
            Assert.Equal("running", (await store.GetAsync(runId, CancellationToken.None))!.Status);
        }
        finally
        {
            await other.StopAsync(CancellationToken.None);
            release.TrySetResult();
        }

        Assert.Equal("done", (await FinishedAsync(env, runId)).Status);
    }

    private static Task<DateTime> LeaseOfAsync(RedeemEnv env, long runId) =>
        env.Db.ExecuteScalarAsync<DateTime>("SELECT lease_until_utc FROM claim_runs WHERE id = @runId", new { runId });

    /// <summary>
    /// Moves the fake clock one tick and waits for the worker's tick to land (<paramref name="landed"/>). The step can be lost
    /// when it is taken before the tick loop has set its next delay on the clock, so after a short real wait without a result
    /// the clock moves exactly one more step; then it only waits. Never more than two steps, so the other node on this clock
    /// (the site's own worker) does not see a lease run out because the runner was slow.
    /// </summary>
    private static async Task<bool> TickAsync(RedeemEnv env, TimeSpan step, Func<Task<bool>> landed)
    {
        var start = TimeProvider.System.GetTimestamp();
        env.Clock.Advance(step);
        if (await Eventually.UntilAsync(landed, TimeSpan.FromSeconds(2)))
            return true;
        // Two steps are enough: only the first can be lost (before the loop set its delay); by the second the delay is set.
        env.Clock.Advance(step);
        var remaining = Eventually.Cap - TimeProvider.System.GetElapsedTime(start);
        return await Eventually.UntilAsync(landed, remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1));
    }

    /// <summary>
    /// The clock of a worker the test builds itself: it sees when the worker's tick loop is parked on the fake clock. Advancing
    /// before the loop has set its next 30 s delay loses the step, so the test waits for the parked tick, not for real time.
    /// </summary>
    private sealed class WatchedClock(FakeTimeProvider inner) : TimeProvider
    {
        private int _parkedTicks;
        private int _setTicks;
        private int _firedTicks;

        public int ParkedTicks => Volatile.Read(ref _parkedTicks);

        /// <summary>
        /// How many 30 s delays the tick loop has set so far. The loop sets the next one only after the tick's work has returned,
        /// so one more than before a step means that tick's database writes are done.
        /// </summary>
        public int SetTicks => Volatile.Read(ref _setTicks);

        /// <summary>How many of those delays the fake clock has fired.</summary>
        public int FiredTicks => Volatile.Read(ref _firedTicks);

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override long GetTimestamp() => inner.GetTimestamp();

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromSeconds(30))
                return inner.CreateTimer(callback, state, dueTime, period);

            var timer = new ParkedTimer(this);
            timer.Inner = inner.CreateTimer(
                s =>
                {
                    timer.Disarm(fired: true);
                    Interlocked.Increment(ref _firedTicks);
                    callback(s);
                },
                state,
                dueTime,
                period
            );
            Interlocked.Increment(ref _setTicks); // before Arm: whoever sees it parked also sees it counted
            timer.Arm(); // only now is the timer registered on the fake clock, so a step taken after this is not lost
            return timer;
        }

        private sealed class ParkedTimer(WatchedClock owner) : ITimer
        {
            private readonly object _gate = new();
            private bool _armed;
            private bool _fired; // the fake clock can fire it (from another thread) before Arm runs: then it must never count

            public ITimer Inner { get; set; } = null!;

            public void Arm()
            {
                lock (_gate)
                {
                    if (_armed || _fired)
                        return;
                    _armed = true;
                    Interlocked.Increment(ref owner._parkedTicks);
                }
            }

            public void Disarm(bool fired)
            {
                lock (_gate)
                {
                    _fired |= fired;
                    if (!_armed)
                        return;
                    _armed = false;
                    Interlocked.Decrement(ref owner._parkedTicks);
                }
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_gate)
                    _fired = false;
                var changed = Inner.Change(dueTime, period);
                if (dueTime == Timeout.InfiniteTimeSpan)
                    Disarm(fired: false);
                else
                    Arm();
                return changed;
            }

            public void Dispose()
            {
                Disarm(fired: true); // a cancelled delay is no longer parked
                Inner.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                Disarm(fired: true);
                return Inner.DisposeAsync();
            }
        }
    }

    // How long a tick's work (database writes on the remote test server) may take after the clock step. It is real time spent on
    // I/O, not a clock wait, so it is generous: a healthy run returns on the first polls.
    private static readonly TimeSpan TickLandedCap = TimeSpan.FromMinutes(2);

    // A tick whose database write fails is logged and tried again at the next tick: that is the worker's design. Three ticks are
    // 90 s, still inside the 2-minute lease, so the other node on this clock (the site's own worker) never sees it run out.
    private const int TicksToLand = 3;

    /// <summary>
    /// Like <see cref="TickAsync"/> for a worker on a <see cref="WatchedClock"/>: waits until its tick loop is parked, moves the
    /// clock exactly one step, waits until that step fired the tick and the tick's work has returned (the loop set its next
    /// delay), then checks <paramref name="landed"/> once. A tick that ran but did not land (its write failed) gets the next
    /// tick, as on the site, up to <see cref="TicksToLand"/>. No real-time guess: each wait is for something the worker did.
    /// Asserts with a message saying which wait failed, and what the worker logged.
    /// </summary>
    private static async Task ParkedTickAsync(RedeemEnv env, WatchedClock clock, TimeSpan step, Func<Task<bool>> landed, WorkerLog log)
    {
        for (var tick = 1; ; tick++)
        {
            Assert.True(await Eventually.UntilAsync(() => clock.ParkedTicks > 0), "the worker never parked a 30 s timer on the fake clock");
            var (set, fired) = (clock.SetTicks, clock.FiredTicks);
            env.Clock.Advance(step);
            Assert.True(await Eventually.UntilAsync(() => clock.FiredTicks > fired), $"the clock step did not fire the parked tick{log}");
            Assert.True(await Eventually.UntilAsync(() => clock.SetTicks > set, TickLandedCap), $"the tick's work did not return{log}");
            if (await landed())
                return;
            Assert.True(tick < TicksToLand, $"{TicksToLand} ticks in a row ran without landing{log}");
        }
    }

    /// <summary>The warnings of a worker the test builds itself, for failure messages (a failed tick is only logged).</summary>
    private sealed class WorkerLog : ILogger<ClaimRunWorker>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (IsEnabled(logLevel))
                _lines.Enqueue(
                    formatter(state, exception) + (exception is null ? "" : $" ({exception.GetType().Name}: {exception.Message})")
                );
        }

        public override string ToString() =>
            _lines.IsEmpty ? "; the worker logged nothing" : "; the worker logged:\n" + string.Join("\n", _lines);
    }

    [Fact]
    public async Task A_long_code_keeps_its_lease_through_the_tick()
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
        await started.Task.WaitAsync(Eventually.Cap);

        // Four minutes pass while one code is in flight: twice the lease. Each step waits for the tick to land.
        for (var i = 0; i < 8; i++)
        {
            var before = await LeaseOfAsync(env, runId);
            Assert.True(await TickAsync(env, TimeSpan.FromSeconds(30), async () => await LeaseOfAsync(env, runId) > before));
        }

        Assert.Equal("running", (await env.Get<ClaimRunStore>().GetAsync(runId, CancellationToken.None))!.Status);
        release.TrySetResult();
        Assert.Equal("done", (await FinishedAsync(env, runId)).Status);
    }

    [Fact]
    public async Task A_run_nobody_holds_is_interrupted_by_a_surviving_nodes_tick_and_its_user_can_start_again()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var orphan = (await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value; // its node is gone: nobody enqueued it

        // One jump past the lease: the orphan has nobody to renew it, and a single tick then sees it expired.
        Assert.True(
            await TickAsync(
                env,
                ClaimRunStore.LeaseFor + TimeSpan.FromSeconds(30),
                async () => (await store.GetAsync(orphan, CancellationToken.None))!.Status == "interrupted"
            )
        );
        Assert.NotNull(await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None));
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task A_worker_stops_when_its_run_was_interrupted_underneath_it()
    {
        using var env = await WithPlayerAsync();
        await env.Configure(s => s with { ClaimRunWorkers = 1 });
        var a = await env.PublishAsync("AAA111");
        var b = await env.PublishAsync("BBB222");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };
        var lost = await StartAsync(env, "lost", a, b);
        await started.Task.WaitAsync(Eventually.Cap);

        // Another node declared the run dead while this node was inside its first code.
        await env.Db.ExecuteAsync(
            "UPDATE claim_runs SET status = 'interrupted', active_user_id = NULL, finished_utc = @now WHERE id = @lost",
            new { lost, now = env.Clock.GetUtcNow().UtcDateTime }
        );
        var next = await StartAsync(env, "next", a); // the single worker takes it only once it is done with the lost run
        release.TrySetResult();
        Assert.Equal("done", (await FinishedAsync(env, next)).Status);

        var run = (await env.Get<ClaimRunStore>().GetAsync(lost, CancellationToken.None))!;
        Assert.Equal("interrupted", run.Status);
        Assert.All(run.Codes, c => Assert.Null(c.Result)); // nothing written, nothing finished
        Assert.DoesNotContain(env.Game.Calls, c => c.Code == "BBB222"); // the second code was never redeemed
    }

    [Fact]
    public async Task Shutdown_mid_run_leaves_the_run_active()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = env.Get<ClaimRunStore>();
        var worker = new ClaimRunWorker(
            store,
            env.Get<IServiceScopeFactory>(),
            env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(),
            env.Clock,
            NullLogger<ClaimRunWorker>.Instance
        );
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };
        await worker.StartAsync(CancellationToken.None);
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

        public override Task<bool> SetResultAsync(long runId, int position, string result, CancellationToken ct)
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
        var store = new FlakyStore(env.Get<Kingshot_Utils.Data.IMySqlDb>(), env.Clock)
        {
            FinishFailures = finishFailures,
            ResultFailures = resultFailures,
        };
        var clock = new WatchedClock(env.Clock);
        var log = new WorkerLog();
        var worker = new ClaimRunWorker(
            store,
            env.Get<IServiceScopeFactory>(),
            env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(),
            clock,
            log
        );
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var user = await UserAsync(env, "a");
            var runId = (await store.TryStartAsync(user, Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
            worker.Enqueue(runId);
            if (step >= TimeSpan.FromSeconds(30))
            {
                // With tick-sized steps, let each tick land before the next step: the site's own worker is another node on this
                // clock and would rightly interrupt a run whose lease nobody renewed in time. Bounded by fake time, not real time.
                while ((await store.GetAsync(runId, CancellationToken.None))!.Active)
                {
                    Assert.True(
                        env.Clock.GetUtcNow() - RedeemEnv.T0 < ClaimRunWorker.PruneEvery,
                        $"the run was still not finished after an hour{log}"
                    );
                    var before = await LeaseOfAsync(env, runId);
                    await ParkedTickAsync(
                        env,
                        clock,
                        step,
                        async () =>
                            await LeaseOfAsync(env, runId) > before || !(await store.GetAsync(runId, CancellationToken.None))!.Active,
                        log
                    );
                }
            }
            else
            {
                Assert.True(
                    await Eventually.UntilAsync(async () =>
                    {
                        env.Clock.Advance(step); // retry waits and the periodic tick both run on this clock
                        return !(await store.GetAsync(runId, CancellationToken.None))!.Active;
                    })
                );
            }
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
    public async Task A_finish_owed_for_longer_than_the_lease_still_ends_done_and_never_interrupted()
    {
        using var env = await WithPlayerAsync();
        var a = await env.PublishAsync("AAA111");
        var store = new FlakyStore(env.Get<Kingshot_Utils.Data.IMySqlDb>(), env.Clock) { FinishFailures = int.MaxValue };
        var clock = new WatchedClock(env.Clock);
        var log = new WorkerLog();
        var worker = new ClaimRunWorker(
            store,
            env.Get<IServiceScopeFactory>(),
            env.Get<Kingshot_Utils.Settings.ISiteSettingsService>(),
            clock,
            log
        );
        await worker.StartAsync(CancellationToken.None);
        try
        {
            var runId = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, [(a, "AAA111")], false, CancellationToken.None))!.Value;
            worker.Enqueue(runId);
            Assert.True(await Eventually.UntilAsync(() => store.FinishCalls >= 1)); // the code is redeemed and the finish is failing

            var started = env.Clock.GetUtcNow();
            while (env.Clock.GetUtcNow() - started <= ClaimRunStore.LeaseFor + TimeSpan.FromSeconds(60))
            {
                var before = await LeaseOfAsync(env, runId);
                await ParkedTickAsync(env, clock, TimeSpan.FromSeconds(30), async () => await LeaseOfAsync(env, runId) > before, log); // the tick renewed it
                Assert.True((await store.GetAsync(runId, CancellationToken.None))!.Active); // never interrupted
            }

            Interlocked.Exchange(ref store.FinishFailures, 0); // the database is back
            await ParkedTickAsync(
                env,
                clock,
                TimeSpan.FromSeconds(30),
                async () => !(await store.GetAsync(runId, CancellationToken.None))!.Active,
                log
            );
            Assert.Equal("done", (await store.GetAsync(runId, CancellationToken.None))!.Status);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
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
