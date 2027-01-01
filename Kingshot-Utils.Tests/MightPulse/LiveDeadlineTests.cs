using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>One visitor fetch has one deadline: the website wait, the request timeout and every API attempt respect it.</summary>
public class LiveDeadlineTests : IClassFixture<SiteFactory>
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
    }

    /// <summary>A website that never answers (until the request is cancelled).</summary>
    private sealed class HangingHandler : HttpMessageHandler
    {
        public int Requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Start);
    private readonly FakeMightPulseClient _api = new();
    private readonly FakeMightPulseClientFactory _factory;
    private readonly FakeSettings _settings = new();
    private readonly ScriptedSiteSource _site = new();
    private readonly ApiKeyPool _pool;
    private readonly StoredResourceStore _stored;
    private readonly ResilientMightPulseClient _client;
    private readonly IMySqlDb _db;
    private readonly ApiCallLog _calls;

    private sealed class CallRow
    {
        public string Source { get; set; } = "";
        public string Status { get; set; } = "";
        public string? Error { get; set; }
        public int? KeyId { get; set; }
    }

    public LiveDeadlineTests(SiteFactory site)
    {
        var db = _db = site.Services.GetRequiredService<IMySqlDb>();
        _calls = site.Services.GetRequiredService<ApiCallLog>();
        db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _stored = new StoredResourceStore(db);
        _factory = new FakeMightPulseClientFactory(_api);
        _pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        _pool.ReloadAsync().GetAwaiter().GetResult();
        _client = new ResilientMightPulseClient(_factory, _pool, new MightPulseCache(_time), _stored, _settings, _time, siteSource: _site, callLog: _calls);
    }

    private async Task<IEnumerable<CallRow>> LoggedAsync(string resourceKey)
    {
        await _calls.FlushAsync();
        return await _db.QueryAsync<CallRow>(
            "SELECT source AS Source, status AS Status, error AS Error, key_id AS KeyId FROM api_calls WHERE resource_key = @resourceKey",
            new { resourceKey }
        );
    }

    private static PlayerResource Player(string id) => new(id, PlayerIdType.GovernorId);

    private Task<MightPulseResult<object>> Refresh(string id, CancellationToken ct = default) =>
        _client.RefreshAsync(Player(id), CallPriority.Interactive, null, ct);

    [Fact]
    public async Task No_deadline_keeps_todays_limits()
    {
        _api.Player.Returns(new PlayerDto());
        using var _ = ApiCallSource.Use(ApiCallSource.RefreshButton);

        var r = await Refresh("1");

        Assert.True(r.IsOk);
        Assert.Equal(60, Assert.Single(_factory.Waits));
    }

    [Fact]
    public async Task A_refresh_button_call_inside_a_deadline_waits_only_for_what_the_deadline_leaves()
    {
        _api.Player.Returns(new PlayerDto());
        using var source = ApiCallSource.Use(ApiCallSource.RefreshButton);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var r = await Refresh("1");

        Assert.True(r.IsOk);
        Assert.Equal(18, Assert.Single(_factory.Waits)); // 20 s left, less two seconds; never the full 60
    }

    /// <summary>A website read that takes <c>cost</c> of the fake clock and has no answer, so the API is asked after it.</summary>
    private sealed class SlowSite(FakeTimeProvider time, TimeSpan cost) : IMightPulseSiteSource
    {
        public Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct)
        {
            time.Advance(cost);
            return Task.FromResult(new SiteFetch<T>(SiteOutcome.Skipped));
        }
    }

    private (ResilientMightPulseClient Client, BackgroundRefreshQueue Queue) ClientWith(IMightPulseSiteSource site)
    {
        ResilientMightPulseClient? client = null;
        var queue = new BackgroundRefreshQueue(() => client!, time: _time);
        client = new ResilientMightPulseClient(
            _factory, _pool, new MightPulseCache(_time), _stored, _settings, _time, siteSource: site, refreshQueue: queue
        );
        return (client, queue);
    }

    [Fact]
    public async Task The_wait_is_measured_when_the_call_is_made_not_when_the_fetch_started()
    {
        _api.Player.Returns(new PlayerDto());
        var (client, _) = ClientWith(new SlowSite(_time, TimeSpan.FromSeconds(12)));
        using var source = ApiCallSource.Use(ApiCallSource.RefreshButton);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var r = await client.RefreshAsync(Player("1"), CallPriority.Interactive, null, CancellationToken.None);

        Assert.True(r.IsOk);
        Assert.Equal(6, Assert.Single(_factory.Waits)); // 8 s were left after the website read, less two seconds (not 18)
    }

    [Fact]
    public async Task With_almost_nothing_left_a_refresh_makes_no_paid_call_and_still_gets_its_follow_up()
    {
        _api.Player.Returns(new PlayerDto());
        var (client, queue) = ClientWith(new SlowSite(_time, TimeSpan.FromSeconds(18)));
        using var source = ApiCallSource.Use(ApiCallSource.RefreshButton);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var r = await client.RefreshAsync(Player("1"), CallPriority.Interactive, null, CancellationToken.None);

        Assert.Equal(MightPulseStatus.Unavailable, r.Status);
        Assert.Equal("timeout", r.ErrorCode);
        Assert.Equal(0, _api.TotalCalls);
        Assert.Empty(_factory.Requests);
        Assert.True(queue.IsQueued(Player("1").Key));
    }

    [Fact]
    public async Task A_refresh_cut_by_the_deadline_queues_a_follow_up_once()
    {
        _api.PlayerGate = new TaskCompletionSource().Task; // the call never completes
        var (client, queue) = ClientWith(new ScriptedSiteSource());
        using var source = ApiCallSource.Use(ApiCallSource.RefreshButton);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var pending = client.RefreshAsync(Player("1"), CallPriority.Interactive, null, CancellationToken.None);
        Assert.True(await Eventually.UntilAsync(() => _api.Player.Calls > 0));
        _time.Advance(TimeSpan.FromSeconds(20));
        var r = await pending;

        Assert.Equal("timeout", r.ErrorCode);
        Assert.True(queue.IsQueued(Player("1").Key));
        Assert.Equal(1, queue.PendingCount); // de-duplicated: a second cut of the same key adds nothing
    }

    [Fact]
    public async Task A_plain_visitor_fetch_cut_by_the_deadline_queues_no_follow_up()
    {
        _api.PlayerGate = new TaskCompletionSource().Task;
        var (client, queue) = ClientWith(new ScriptedSiteSource());
        using var source = ApiCallSource.Use(ApiCallSource.Visitor);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var pending = client.RefreshAsync(Player("1"), CallPriority.Interactive, null, CancellationToken.None);
        Assert.True(await Eventually.UntilAsync(() => _api.Player.Calls > 0));
        _time.Advance(TimeSpan.FromSeconds(20));
        await pending;

        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public async Task A_plain_visitor_fetch_inside_a_deadline_sends_no_wait()
    {
        _api.Player.Returns(new PlayerDto());
        using var source = ApiCallSource.Use(ApiCallSource.Visitor);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var r = await Refresh("1");

        Assert.True(r.IsOk);
        Assert.Null(Assert.Single(_factory.Waits));
    }

    [Fact]
    public async Task An_api_call_past_the_deadline_ends_as_timeout_and_is_not_held_against_the_key()
    {
        _api.PlayerGate = new TaskCompletionSource().Task; // the call never completes

        // More cut-off calls than the breaker tolerates: a key blamed for them would be open by the end.
        for (var i = 1; i <= 6; i++)
        {
            var id = i.ToString();
            using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));
            var calls = _api.Player.Calls;
            var pending = Refresh(id);
            Assert.True(await Eventually.UntilAsync(() => _api.Player.Calls > calls));

            _time.Advance(TimeSpan.FromSeconds(20));
            var r = await pending;

            Assert.Equal(MightPulseStatus.Unavailable, r.Status);
            Assert.Equal("timeout", r.ErrorCode);
            Assert.Null(await _stored.GetAsync(Player(id).Key));
            Assert.False(Assert.Single(_pool.Snapshot()).BreakerOpen);
        }
    }

    [Fact]
    public async Task A_call_cut_off_by_the_deadline_is_counted()
    {
        _api.PlayerGate = new TaskCompletionSource().Task;
        using var source = ApiCallSource.Use(ApiCallSource.TransfersPage);
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var pending = Refresh("701");
        Assert.True(await Eventually.UntilAsync(() => _api.Player.Calls > 0));
        _time.Advance(TimeSpan.FromSeconds(20));
        await pending;

        var row = Assert.Single(await LoggedAsync(Player("701").Key));
        Assert.Equal(
            (ApiCallSource.TransfersPage, "Unavailable", "timeout", 1),
            (row.Source, row.Status, row.Error, row.KeyId)
        );
    }

    [Fact]
    public async Task A_passed_deadline_makes_no_call()
    {
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(-1));

        var r = await Refresh("1");

        Assert.Equal(MightPulseStatus.Unavailable, r.Status);
        Assert.Equal("timeout", r.ErrorCode);
        Assert.Empty(_site.Asked);
        Assert.Empty(_factory.Requests);
        Assert.Equal(0, _api.TotalCalls);
    }

    [Fact]
    public async Task A_callers_own_cancellation_is_not_reported_as_the_deadline()
    {
        _api.PlayerGate = new TaskCompletionSource().Task;
        using var cts = new CancellationTokenSource();
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(20));

        var pending = Refresh("702", cts.Token);
        Assert.True(await Eventually.UntilAsync(() => _api.Player.Calls > 0));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(await LoggedAsync(Player("702").Key));
    }

    private static readonly string KvkUrl = "https://mightpulse.com/api/kvk/scores/1";

    private MightPulseSiteSource Source(HttpMessageHandler handler, SiteSettings s) =>
        new(new Factory(handler), new FakeSettings { Current = s }, _time);

    [Fact]
    public async Task The_site_source_wait_is_capped_by_the_deadline()
    {
        var http = new RoutingHttpHandler().On(KvkUrl, HttpStatusCode.OK, TestFixtures.Read("site_kvk_scores.json"), "application/json");
        var source = Source(http, new SiteSettings { SiteSourcePerMinute = 2, SiteSourceMaxWaitSeconds = 60, SiteSourceRespectRobots = false });

        var first = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);
        Assert.Equal(SiteOutcome.Ok, first.Outcome);

        // The next turn is 30 s away; without a deadline it would wait (the limit is 60 s).
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(5));
        var second = await source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);

        Assert.Equal(SiteOutcome.Busy, second.Outcome);
        Assert.Equal(1, http.CountFor(KvkUrl));
    }

    [Fact]
    public async Task The_site_source_timeout_is_capped_by_the_deadline()
    {
        var hang = new HangingHandler();
        var source = Source(hang, new SiteSettings { SiteSourceTimeoutSeconds = 60, SiteSourceRespectRobots = false });
        using var deadline = LiveDeadline.Use(_time.GetUtcNow().AddSeconds(5));

        var pending = source.TryGetAsync<KvkScoresDto>(new KvkScoresResource(1), CancellationToken.None);
        Assert.True(await Eventually.UntilAsync(() => Volatile.Read(ref hang.Requests) > 0));
        Assert.False(pending.IsCompleted);

        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(SiteOutcome.Timeout, (await pending).Outcome);
    }
}
