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

        public SiteSettings? Peek() => Current;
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
}
