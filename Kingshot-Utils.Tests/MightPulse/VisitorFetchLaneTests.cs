using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>The visitor lane: one shared fetch per resource, a bounded number side by side, a bounded number waiting, and a key never stuck.</summary>
public sealed class VisitorFetchLaneTests : IAsyncLifetime
{
    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = new();

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }

        /// <summary>When set, the in-memory copy is not available (as before the first load).</summary>
        public bool Missing { get; set; }

        public SiteSettings? Peek() => Missing ? null : Current;
    }

    /// <summary>Every fetch waits for the test to complete it; remembers what it ran under.</summary>
    private sealed class FakeRefresher(TimeProvider time) : IMightPulseRefresher
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, TaskCompletionSource<MightPulseResult<object>>> _gates = new();
        private int _running;

        public List<string> Started { get; } = [];
        public int MaxRunning { get; private set; }
        public string? Source { get; private set; }
        public TimeSpan? Remaining { get; private set; }
        public Exception? Throw { get; set; }
        public CancellationToken LastToken { get; private set; }

        public int Running
        {
            get
            {
                lock (_gate)
                    return _running;
            }
        }

        public int StartedCount
        {
            get
            {
                lock (_gate)
                    return Started.Count;
            }
        }

        public async Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct)
        {
            TaskCompletionSource<MightPulseResult<object>> gate;
            lock (_gate)
            {
                Started.Add(r.Key);
                _running++;
                MaxRunning = Math.Max(MaxRunning, _running);
                Source = ApiCallSource.Now;
                Remaining = LiveDeadline.Remaining(time);
                LastToken = ct;
                gate = _gates[r.Key] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            try
            {
                if (Throw is { } ex)
                    throw ex;
                return await gate.Task.WaitAsync(ct);
            }
            finally
            {
                lock (_gate)
                    _running--;
            }
        }

        public void Complete(string key, MightPulseStatus status = MightPulseStatus.Ok) =>
            _gates[key].SetResult(new MightPulseResult<object>(status, ResourceKey: key));

        public bool IsStarted(string key)
        {
            lock (_gate)
                return Started.Contains(key);
        }

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeSettings _settings = new();
    private readonly FakeRefresher _refresher;
    private readonly VisitorFetchLane _lane;

    public VisitorFetchLaneTests()
    {
        _refresher = new FakeRefresher(_time);
        _lane = new VisitorFetchLane(() => _refresher, _settings, _time);
    }

    public Task InitializeAsync() => _lane.StartAsync(CancellationToken.None);

    public async Task DisposeAsync() => await _lane.StopAsync(CancellationToken.None);

    private static PlayerResource Player(int n) => new(n.ToString(), PlayerIdType.GovernorId);

    [Fact]
    public async Task Two_starts_for_one_key_share_one_fetch()
    {
        var first = _lane.TryStart(Player(1));
        var second = _lane.TryStart(Player(1));

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));
        Assert.Equal(1, _lane.PendingCount);

        _refresher.Complete(Player(1).Key);

        Assert.Equal(MightPulseStatus.Ok, (await first!).Status);
        Assert.Equal(MightPulseStatus.Ok, (await second!).Status);
        Assert.Single(_refresher.Started);
        Assert.False(_lane.InFlight(Player(1).Key));
        Assert.Equal(0, _lane.PendingCount);
    }

    [Fact]
    public async Task No_more_than_the_set_number_run_side_by_side()
    {
        _settings.Current = new SiteSettings { VisitorLaneWorkers = 2 };
        var tasks = Enumerable.Range(1, 5).Select(n => _lane.TryStart(Player(n))!).ToList();

        Assert.True(await Eventually.UntilAsync(() => _refresher.Running == 2));
        Assert.Equal(2, _refresher.StartedCount);
        Assert.Equal(5, _lane.PendingCount); // waiting plus running

        _refresher.Complete(Player(1).Key);

        Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(3).Key)));
        for (var n = 2; n <= 5; n++)
        {
            Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(n).Key)));
            _refresher.Complete(Player(n).Key);
        }

        await Task.WhenAll(tasks);
        Assert.Equal(2, _refresher.MaxRunning);
    }

    [Fact]
    public async Task A_full_lane_refuses()
    {
        var capacity = SiteSettings.MinVisitorLaneCapacity;
        _settings.Current = new SiteSettings { VisitorLaneCapacity = capacity };
        for (var n = 1; n <= capacity; n++)
            Assert.NotNull(_lane.TryStart(Player(n)));

        Assert.Null(_lane.TryStart(Player(capacity + 1)));
        Assert.False(_lane.InFlight(Player(capacity + 1).Key));
        Assert.Equal(capacity, _lane.PendingCount);
        // A key that is already in flight is still shared when the lane is full.
        Assert.NotNull(_lane.TryStart(Player(1)));

        Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(1).Key)));
        _refresher.Complete(Player(1).Key);
        Assert.True(await Eventually.UntilAsync(() => !_lane.InFlight(Player(1).Key)));

        Assert.NotNull(_lane.TryStart(Player(capacity + 1)));
    }

    [Fact]
    public async Task A_fetch_runs_under_the_visitor_source_with_a_deadline()
    {
        var task = _lane.TryStart(Player(1))!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        Assert.Equal(ApiCallSource.Visitor, _refresher.Source);
        Assert.Equal(TimeSpan.FromSeconds(20), _refresher.Remaining);
        Assert.False(_refresher.LastToken.IsCancellationRequested);

        _refresher.Complete(Player(1).Key);
        await task;
    }

    [Fact]
    public async Task A_fetch_can_be_charged_to_another_source()
    {
        var task = _lane.TryStart(Player(1), source: ApiCallSource.RefreshButton)!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        Assert.Equal(ApiCallSource.RefreshButton, _refresher.Source);

        _refresher.Complete(Player(1).Key);
        await task;
    }

    [Fact]
    public async Task The_deadline_follows_the_setting()
    {
        _settings.Current = new SiteSettings { VisitorFetchSeconds = 45 };
        var task = _lane.TryStart(Player(1))!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        Assert.Equal(TimeSpan.FromSeconds(45), _refresher.Remaining);

        _refresher.Complete(Player(1).Key);
        await task;
    }

    [Fact]
    public async Task A_throwing_fetch_completes_as_unavailable_and_frees_the_key()
    {
        _refresher.Throw = new InvalidOperationException("boom");

        var task = _lane.TryStart(Player(1))!;

        var outcome = await task!;
        Assert.Equal(MightPulseStatus.Unavailable, outcome.Status);
        Assert.Equal("error", outcome.ErrorCode);
        Assert.False(_lane.InFlight(Player(1).Key));
        Assert.Equal(0, _lane.PendingCount);

        // The lane still works, and the same key can be started again.
        _refresher.Throw = null;
        var again = _lane.TryStart(Player(1))!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 2));
        _refresher.Complete(Player(1).Key);
        Assert.Equal(MightPulseStatus.Ok, (await again!).Status);
    }

    [Fact]
    public async Task A_custom_work_replaces_the_default_fetch()
    {
        var task = _lane.TryStart(Player(1), (_, _) => Task.FromResult(new MightPulseResult<object>(MightPulseStatus.NotFound)))!;

        Assert.Equal(MightPulseStatus.NotFound, (await task!).Status);
        Assert.Equal(0, _refresher.StartedCount);
    }

    [Fact]
    public async Task A_finished_fetch_keeps_its_error_code_and_retry_delay()
    {
        var task = _lane.TryStart(
            Player(1),
            (_, _) => Task.FromResult(new MightPulseResult<object>(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(30), ErrorCode: "upstream"))
        )!;

        Assert.Equal(new LaneOutcome(MightPulseStatus.Pending, "upstream", TimeSpan.FromSeconds(30)), await task);
    }

    [Fact]
    public async Task Changing_the_worker_setting_applies_without_a_restart()
    {
        _settings.Current = new SiteSettings { VisitorLaneWorkers = 1 };
        var tasks = Enumerable.Range(1, 3).Select(n => _lane.TryStart(Player(n))!).ToList();
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        _settings.Current = new SiteSettings { VisitorLaneWorkers = 3 };

        // The two that were held back start with no new key and no fetch ending.
        Assert.True(await Eventually.UntilAsync(() => _refresher.Running == 3));
        for (var n = 1; n <= 3; n++)
            _refresher.Complete(Player(n).Key);
        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task Shutdown_finishes_waiting_and_running_fetches_and_frees_every_key()
    {
        _settings.Current = new SiteSettings { VisitorLaneWorkers = 1 };
        var running = _lane.TryStart(Player(1))!;
        var waiting = _lane.TryStart(Player(2))!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        await _lane.StopAsync(CancellationToken.None);

        Assert.Equal(MightPulseStatus.Unavailable, (await running!).Status);
        Assert.Equal(MightPulseStatus.Unavailable, (await waiting!).Status);
        Assert.Equal(0, _lane.PendingCount);
        Assert.False(_lane.InFlight(Player(2).Key));
        Assert.Null(_lane.TryStart(Player(3))); // nothing new once the host is stopping
        Assert.False(_refresher.IsStarted(Player(2).Key));
    }

    // ------------------------------------------------------------------------------------------ per-visitor cap --

    private void CapAt(int perVisitor) => _settings.Current = new SiteSettings { VisitorLanePerVisitor = perVisitor };

    [Fact]
    public async Task A_visitor_at_the_cap_is_refused_and_nothing_is_queued()
    {
        CapAt(2);
        Assert.NotNull(_lane.TryStart(Player(1), owner: "ip:a"));
        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:a"));

        Assert.Null(_lane.TryStart(Player(3), owner: "ip:a"));

        Assert.False(_lane.InFlight(Player(3).Key));
        Assert.Equal(2, _lane.PendingCount);
        Assert.Equal(2, _lane.OwnedBy("ip:a"));
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 2));
        Assert.False(_refresher.IsStarted(Player(3).Key));
    }

    [Fact]
    public void A_different_visitor_is_still_accepted_while_the_first_is_at_the_cap()
    {
        CapAt(1);
        Assert.NotNull(_lane.TryStart(Player(1), owner: "ip:a"));
        Assert.Null(_lane.TryStart(Player(2), owner: "ip:a"));

        Assert.NotNull(_lane.TryStart(Player(3), owner: "ip:b"));
        Assert.Equal(1, _lane.OwnedBy("ip:b"));
    }

    [Fact]
    public async Task Joining_a_fetch_in_flight_is_allowed_and_not_counted()
    {
        CapAt(1);
        var first = _lane.TryStart(Player(1), owner: "ip:a");
        // The owner at its cap and another visitor both join the same key.
        var again = _lane.TryStart(Player(1), owner: "ip:a");
        var joined = _lane.TryStart(Player(1), owner: "ip:b");

        Assert.Same(first, again);
        Assert.Same(first, joined);
        Assert.Equal(1, _lane.OwnedBy("ip:a"));
        Assert.Equal(0, _lane.OwnedBy("ip:b")); // the joiner owns nothing, so it can still start its own
        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:b"));

        Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(1).Key)));
        _refresher.Complete(Player(1).Key);
        await first!;
    }

    [Fact]
    public async Task The_count_is_released_when_a_fetch_completes()
    {
        CapAt(1);
        var task = _lane.TryStart(Player(1), owner: "ip:a")!;
        Assert.Null(_lane.TryStart(Player(2), owner: "ip:a"));
        Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(1).Key)));

        _refresher.Complete(Player(1).Key);
        await task;

        // The owner is released before the waiters are told, so the next start is accepted at once.
        Assert.Equal(0, _lane.OwnedBy("ip:a"));
        Assert.Equal(0, _lane.OwnerEntries);
        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:a"));
    }

    [Fact]
    public async Task The_count_is_released_when_a_fetch_throws()
    {
        CapAt(1);
        _refresher.Throw = new InvalidOperationException("boom");

        await _lane.TryStart(Player(1), owner: "ip:a")!;

        Assert.Equal(0, _lane.OwnedBy("ip:a"));
        Assert.Equal(0, _lane.OwnerEntries);
        _refresher.Throw = null;
        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:a"));
    }

    [Fact]
    public async Task The_count_is_released_when_a_fetch_is_cut_by_its_deadline()
    {
        CapAt(1);
        // What the client does when the fetch's deadline passes: the call ends with a cancellation that is not the host stopping.
        var task = _lane.TryStart(Player(1), (_, _) => throw new OperationCanceledException("deadline"), owner: "ip:a")!;

        Assert.Equal(MightPulseStatus.Unavailable, (await task).Status);
        Assert.Equal(0, _lane.OwnedBy("ip:a"));
        Assert.Equal(0, _lane.OwnerEntries);
        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:a"));
    }

    [Fact]
    public async Task The_count_is_released_for_running_and_waiting_fetches_at_shutdown()
    {
        _settings.Current = new SiteSettings { VisitorLaneWorkers = 1, VisitorLanePerVisitor = 2 };
        var running = _lane.TryStart(Player(1), owner: "ip:a")!;
        var waiting = _lane.TryStart(Player(2), owner: "ip:a")!;
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 1));

        await _lane.StopAsync(CancellationToken.None);
        await Task.WhenAll(running, waiting);

        Assert.Equal(0, _lane.OwnedBy("ip:a"));
        Assert.Equal(0, _lane.OwnerEntries);
    }

    [Fact]
    public void A_null_owner_is_never_capped()
    {
        CapAt(1);

        for (var n = 1; n <= 8; n++)
            Assert.NotNull(_lane.TryStart(Player(n)));

        Assert.Equal(0, _lane.OwnerEntries);
    }

    [Fact]
    public void The_cap_follows_the_setting_without_a_restart()
    {
        CapAt(1);
        Assert.NotNull(_lane.TryStart(Player(1), owner: "ip:a"));
        Assert.Null(_lane.TryStart(Player(2), owner: "ip:a"));

        CapAt(2);

        Assert.NotNull(_lane.TryStart(Player(2), owner: "ip:a"));
    }

    [Fact]
    public void Without_settings_the_cap_is_the_default_never_unlimited_and_never_zero()
    {
        _settings.Missing = true;

        for (var n = 1; n <= 10; n++)
            Assert.NotNull(_lane.TryStart(Player(n), owner: "ip:a"));

        Assert.Null(_lane.TryStart(Player(11), owner: "ip:a"));
        Assert.Equal(10, new SiteSettings().VisitorLanePerVisitor);
    }

    [Fact]
    public async Task Simultaneous_starts_by_one_visitor_never_pass_the_cap()
    {
        CapAt(3);
        Assert.NotNull(_lane.TryStart(Player(1000), owner: "ip:a"));
        Assert.NotNull(_lane.TryStart(Player(1001), owner: "ip:a")); // one below the cap of 3 now
        using var go = new ManualResetEventSlim();
        var starters = Enumerable
            .Range(1, 32)
            .Select(n => Task.Run(() =>
            {
                go.Wait();
                return _lane.TryStart(Player(n), owner: "ip:a") is not null; // a bool, so Task.Run does not wait on the fetch itself
            }))
            .ToList();

        go.Set();
        var accepted = (await Task.WhenAll(starters)).Count(started => started);

        Assert.Equal(1, accepted);
        Assert.Equal(3, _lane.OwnedBy("ip:a"));
        Assert.Equal(3, _lane.PendingCount);
    }

    [Fact]
    public async Task A_visitor_with_no_fetches_left_has_no_entry()
    {
        CapAt(3);
        var tasks = Enumerable.Range(1, 3).Select(n => _lane.TryStart(Player(n), owner: "ip:a" + n % 2)!).ToList();
        Assert.Equal(2, _lane.OwnerEntries);
        Assert.True(await Eventually.UntilAsync(() => _refresher.StartedCount == 2)); // two workers by default

        for (var n = 1; n <= 3; n++)
        {
            Assert.True(await Eventually.UntilAsync(() => _refresher.IsStarted(Player(n).Key)));
            _refresher.Complete(Player(n).Key);
        }

        await Task.WhenAll(tasks);
        Assert.Equal(0, _lane.OwnerEntries);
    }
}
