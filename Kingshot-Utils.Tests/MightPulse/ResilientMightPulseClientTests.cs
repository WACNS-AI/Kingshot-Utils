using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class ResilientMightPulseClientTests : IClassFixture<SiteFactory>
{
    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = new();
        public Action? OnGet { get; set; }

        public Task<SiteSettings> GetAsync(CancellationToken ct = default)
        {
            OnGet?.Invoke();
            return Task.FromResult(Current);
        }

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeMightPulseClient _inner = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeApiKeyStore _store = new FakeApiKeyStore().Add(1);
    private readonly FakeMightPulseClientFactory _factory;
    private readonly ApiKeyPool _pool;
    private readonly MightPulseCache _cache;
    private readonly IMySqlDb _db;
    private readonly StoredResourceStore _stored;
    private readonly ResilientMightPulseClient _client;

    private QuotaGovernor Gov => _pool.LeaseOf(1)!.Governor;
    private CircuitBreaker Brk => _pool.LeaseOf(1)!.Breaker;

    public ResilientMightPulseClientTests(SiteFactory site)
    {
        _db = site.Services.GetRequiredService<IMySqlDb>();
        _db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _stored = new StoredResourceStore(_db);
        _factory = new FakeMightPulseClientFactory(_inner);
        _pool = new ApiKeyPool(_store, _time);
        _pool.ReloadAsync().GetAwaiter().GetResult();
        _cache = new MightPulseCache(_time);
        _client = new ResilientMightPulseClient(_factory, _pool, _cache, _stored, _settings, _time);
    }

    private static MightPulseResult<PlayerDto> Ok() => new(MightPulseStatus.Ok, new PlayerDto());

    private ResilientMightPulseClient NewInstance(MightPulseCache? cache = null) =>
        new(_factory, _pool, cache ?? new MightPulseCache(_time), _stored, _settings, _time);

    private static string PlayerKey(string id) => new PlayerResource(id, PlayerIdType.GovernorId).Key;

    [Fact]
    public async Task Cold_call_fetches_and_stores_in_db()
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto(), AgeSeconds: 120);
        var r = await _client.GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.Equal(1, _inner.Player.Calls);
        var copy = await _stored.GetAsync(PlayerKey("1"));
        Assert.NotNull(copy);
        Assert.Equal(MightPulseStatus.Ok, copy!.Status);
        Assert.Equal(_time.GetUtcNow(), copy.FetchedUtc);
        Assert.Equal(120, copy.DataAgeSeconds);
        Assert.Equal(1, copy.ApiKeyId);
        Assert.Null(copy.RefreshedByUserId);
        Assert.Equal(1, await _db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM stored_resources"));
    }

    [Fact]
    public async Task Second_call_hits_memory_without_api_call_or_db_read()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        await _db.ExecuteAsync("DELETE FROM stored_resources"); // memory alone must answer
        _time.Advance(TimeSpan.FromMinutes(9));
        var b = await _client.GetPlayerAsync("1");
        Assert.Equal(1, _inner.Player.Calls);
        Assert.True(b.IsOk);
        Assert.False(b.IsStale);
    }

    [Fact]
    public async Task Stored_copy_served_after_restart_without_api_call()
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto(), AgeSeconds: 30);
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromHours(2));

        var restarted = NewInstance(); // new cache instance, same store
        var r = await restarted.GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.False(r.IsStale);
        Assert.Equal(1, _inner.Player.Calls);
        Assert.Equal(2 * 3600 + 30, r.AgeSeconds);
    }

    [Fact]
    public async Task Stored_copy_served_regardless_of_age_when_auto_refresh_disabled()
    {
        _settings.Current = new SiteSettings { AutoRefreshAgeHours = 0 };
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromDays(60));

        var r = await NewInstance().GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.Equal(1, _inner.Player.Calls);
        Assert.Equal(60 * 24 * 3600, r.AgeSeconds);
    }

    [Fact]
    public async Task Memory_expiry_falls_back_to_the_stored_copy_not_the_api()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromHours(25)); // past the memory retention
        var r = await _client.GetPlayerAsync("1");
        Assert.True(r.IsOk);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task Different_ids_and_id_types_are_different_resources()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        await _client.GetPlayerAsync("2");
        await _client.GetPlayerAsync("1", idType: PlayerIdType.Uid);
        Assert.Equal(3, _inner.Player.Calls);
    }

    [Fact]
    public async Task Player_lookup_with_any_include_fetches_all_includes_once()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1", PlayerIncludes.Base);
        await _client.GetPlayerAsync("1", PlayerIncludes.Heroes);
        await _client.GetPlayerAsync("1", PlayerIncludes.All);
        Assert.Equal(1, _inner.Player.Calls);
        Assert.Equal(PlayerIncludes.All, _inner.LastPlayerRequest!.Value.Include);
    }

    [Fact]
    public async Task Resources_fetch_the_widest_form_and_batches_share_one_key_per_id_set()
    {
        _inner.Alliance.Result = new(MightPulseStatus.Ok, new AllianceDto());
        _inner.Kingdom.Result = new(MightPulseStatus.Ok, new KingdomDetailDto());
        _inner.Ranks.Result = new(MightPulseStatus.Ok, new RanksDto());
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());

        await _client.GetAllianceAsync(5, "AbC", AllianceIncludes.Info);
        await _client.GetAllianceAsync(5, "AbC");
        await _client.GetKingdomAsync(5);
        await _client.GetKingdomAsync(5, includeBoards: true);
        await _client.GetRanksAsync(5, "kills", 10);
        await _client.GetRanksAsync(5, "kills", 100);
        await _client.GetPlayersAsync(["3", "1", "2"], PlayerIncludes.Base);
        await _client.GetPlayersAsync(["1", "2", "3"], PlayerIncludes.All);

        Assert.Equal(1, _inner.Alliance.Calls);
        Assert.Equal(AllianceIncludes.Info | AllianceIncludes.Roster, _inner.AllianceRequests.Single().Include);
        Assert.Equal(1, _inner.Kingdom.Calls);
        Assert.True(_inner.KingdomRequests.Single().IncludeBoards);
        Assert.Equal(1, _inner.Ranks.Calls);
        Assert.Equal(100, _inner.RanksRequests.Single().Limit);
        Assert.Equal(1, _inner.PlayersBatch.Calls);
        Assert.Equal(PlayerIncludes.All, _inner.LastBatchRequest!.Value.Include);
    }

    [Fact]
    public async Task Result_carries_resource_key_and_data_time()
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto(), AgeSeconds: 120);
        var fetched = await _client.GetPlayerAsync("1");
        var expected = _time.GetUtcNow().AddSeconds(-120);
        Assert.Equal(PlayerKey("1"), fetched.ResourceKey);
        Assert.Equal(expected, fetched.DataTime);
        Assert.Equal(120, fetched.AgeSeconds);

        _time.Advance(TimeSpan.FromSeconds(60));
        var fromMemory = await _client.GetPlayerAsync("1");
        Assert.Equal(expected, fromMemory.DataTime);
        Assert.Equal(180, fromMemory.AgeSeconds);

        var fromStore = await NewInstance().GetPlayerAsync("1");
        Assert.Equal(PlayerKey("1"), fromStore.ResourceKey);
        Assert.Equal(expected, fromStore.DataTime);
        Assert.Equal(180, fromStore.AgeSeconds);
    }

    [Fact]
    public async Task Every_resource_kind_is_stored_and_served_without_a_second_call()
    {
        _inner.Kingdom.Result = new(MightPulseStatus.Ok, new KingdomDetailDto());
        _inner.Kingdoms.Result = new(MightPulseStatus.Ok, new KingdomPage());
        _inner.KvkScores.Result = new(MightPulseStatus.Ok, new KvkScoresDto());
        _inner.Events.Result = new(MightPulseStatus.Ok, new KingdomEventsDto());
        _inner.Kvk.Result = new(MightPulseStatus.Ok, new KvkDto());
        _inner.KvkMatchups.Result = new(MightPulseStatus.Ok, new KvkMatchupsDto());
        for (var i = 0; i < 2; i++)
        {
            await _client.GetKingdomAsync(1);
            await _client.GetKingdomsAsync(2, 24);
            await _client.GetKvkScoresAsync(1);
            await _client.GetEventsAsync(1);
            await _client.GetKvkAsync(1);
            await _client.GetKvkMatchupsAsync();
            _time.Advance(TimeSpan.FromDays(1));
        }

        Assert.Equal(
            6,
            _inner.Kingdom.Calls
                + _inner.Kingdoms.Calls
                + _inner.KvkScores.Calls
                + _inner.Events.Calls
                + _inner.Kvk.Calls
                + _inner.KvkMatchups.Calls
        );
        var keys = (await _stored.SearchAsync(null, 50)).Select(c => c.Key).Order().ToList();
        Assert.Equal(["events:1", "kingdom:1", "kingdoms:2:24", "kvk:1", "kvkmatchups", "kvkscores:1"], keys);
    }

    [Fact]
    public async Task A_batch_of_50_ids_is_stored_and_served_after_restart()
    {
        var ids = Enumerable.Range(0, 50).Select(i => (100_000_000_000L + i).ToString()).ToList();
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());
        await _client.GetPlayersAsync(ids);
        Assert.Equal(1, (await _stored.StatsAsync()).Count);
        Assert.True((await NewInstance().GetPlayersAsync(ids)).IsOk);
        Assert.Equal(1, _inner.PlayersBatch.Calls);
    }

    private sealed class ThrowingDb : IMySqlDb
    {
        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("db down");

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("db down");

        public Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new InvalidOperationException("db down");

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new InvalidOperationException("db down");

        public Task InTransactionAsync(
            Func<MySqlConnector.MySqlConnection, MySqlConnector.MySqlTransaction, Task> work,
            CancellationToken ct = default
        ) => throw new InvalidOperationException("db down");

        public Task<MySqlConnector.MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) =>
            throw new InvalidOperationException("db down");
    }

    [Fact]
    public async Task Database_failure_does_not_break_the_live_path()
    {
        var client = new ResilientMightPulseClient(
            _factory,
            _pool,
            new MightPulseCache(_time),
            new StoredResourceStore(new ThrowingDb()),
            _settings,
            _time
        );
        _inner.Player.Result = Ok();
        var a = await client.GetPlayerAsync("1");
        var b = await client.GetPlayerAsync("1"); // memory still serves it
        Assert.True(a.IsOk && b.IsOk);
        Assert.Equal(1, _inner.Player.Calls);
    }

    private sealed class CancelOnLeaseFactory(IMightPulseClientFactory inner, CancellationTokenSource cts) : IMightPulseClientFactory
    {
        public IMightPulseClient ForLease(ApiKeyLease lease, int? maxAgeSeconds, int? waitSeconds = null)
        {
            cts.Cancel();
            return inner.ForLease(lease, maxAgeSeconds, waitSeconds);
        }
    }

    [Fact]
    public async Task A_cancelled_caller_does_not_throw_away_a_paid_result()
    {
        using var cts = new CancellationTokenSource();
        var client = new ResilientMightPulseClient(new CancelOnLeaseFactory(_factory, cts), _pool, _cache, _stored, _settings, _time);
        _inner.Player.Result = Ok();
        var r = await client.GetPlayerAsync("1", ct: cts.Token);
        Assert.True(r.IsOk);
        Assert.NotNull(await _stored.GetAsync(PlayerKey("1")));
    }

    [Fact]
    public async Task Alliance_tags_differing_only_in_case_are_separate_resources()
    {
        _inner.Alliance.Result = new(MightPulseStatus.Ok, new AllianceDto { Tag = "AbC" });
        await _client.GetAllianceAsync(5, "AbC");
        _inner.Alliance.Result = new(MightPulseStatus.Ok, new AllianceDto { Tag = "abc" });
        await _client.GetAllianceAsync(5, "abc");
        var again = await NewInstance().GetAllianceAsync(5, "AbC");
        Assert.Equal("AbC", again.Value!.Tag);
        Assert.Equal(2, _inner.Alliance.Calls);
    }

    [Fact]
    public async Task Stored_copy_is_flagged_stale_only_when_a_live_call_cannot_be_made()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        Assert.False((await _client.GetPlayerAsync("1")).IsStale);
        Assert.False((await NewInstance().GetPlayerAsync("1")).IsStale);

        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        Assert.True((await _client.GetPlayerAsync("1")).IsStale); // memory
        Assert.True((await NewInstance().GetPlayerAsync("1")).IsStale); // store
        _settings.Current = new SiteSettings();

        Gov.Block(TimeSpan.FromMinutes(5)); // no key available
        Assert.True((await _client.GetPlayerAsync("1")).IsStale);
        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.False((await _client.GetPlayerAsync("1")).IsStale);

        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("x" + i);
        Assert.True(Brk.IsOpen); // circuit open
        Assert.True((await _client.GetPlayerAsync("1")).IsStale);
    }

    [Fact]
    public async Task NotFound_remembered_for_5_minutes_not_stored()
    {
        _inner.KvkScores.Result = new(MightPulseStatus.NotFound, ErrorCode: "scores_unavailable");
        var a = await _client.GetKvkScoresAsync(7);
        _time.Advance(TimeSpan.FromMinutes(4));
        var b = await _client.GetKvkScoresAsync(7);
        Assert.Equal(MightPulseStatus.NotFound, a.Status);
        Assert.Equal(MightPulseStatus.NotFound, b.Status);
        Assert.Equal(1, _inner.KvkScores.Calls);
        Assert.Equal(0, (await _stored.StatsAsync()).Count);

        _time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        await _client.GetKvkScoresAsync(7);
        Assert.Equal(2, _inner.KvkScores.Calls);
        Assert.Equal(0, (await _stored.StatsAsync()).Count);
    }

    [Fact]
    public async Task Refresh_bypasses_stored_copy_and_sends_force_fresh()
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto { GovernorId = 1 }, AgeSeconds: 600);
        await _client.GetPlayerAsync("1");
        Assert.All(_factory.Requests, x => Assert.Null(x.MaxAgeSeconds));
        _time.Advance(TimeSpan.FromHours(1));
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto { GovernorId = 2 }, AgeSeconds: 0);

        var r = await _client.RefreshAsync(new PlayerResource("1", PlayerIdType.GovernorId), CallPriority.Interactive, 42, default);

        Assert.Equal(MightPulseStatus.Ok, r.Status);
        Assert.Equal(2, _inner.Player.Calls);
        Assert.Equal(60, _factory.Requests.Last().MaxAgeSeconds); // the Refresh button asks for live data
        Assert.Equal(PlayerKey("1"), r.ResourceKey);
        var copy = await _stored.GetAsync(PlayerKey("1"));
        Assert.Equal(_time.GetUtcNow(), copy!.FetchedUtc);
        Assert.Equal(42L, copy.RefreshedByUserId);
        Assert.Equal(1, copy.ApiKeyId);
        Assert.Equal(0, copy.DataAgeSeconds);
        var after = await _client.GetPlayerAsync("1"); // memory was replaced too
        Assert.Equal(2L, after.Value!.GovernorId);
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Failed_refresh_keeps_previous_copy()
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto { GovernorId = 1 });
        await _client.GetPlayerAsync("1");
        var before = await _stored.GetAsync(PlayerKey("1"));
        _time.Advance(TimeSpan.FromHours(1));

        foreach (var failure in new[] { MightPulseStatus.Unavailable, MightPulseStatus.NotFound, MightPulseStatus.LookupFailed })
        {
            _inner.Player.Result = new(failure);
            var r = await _client.RefreshAsync(new PlayerResource("1", PlayerIdType.GovernorId), CallPriority.Interactive, 7, default);
            Assert.Equal(failure, r.Status);
        }

        var after = await _stored.GetAsync(PlayerKey("1"));
        Assert.Equal(before!.Json, after!.Json);
        Assert.Equal(before.FetchedUtc, after.FetchedUtc);
        Assert.Null(after.RefreshedByUserId);
        var served = await _client.GetPlayerAsync("1");
        Assert.True(served.IsOk);
        Assert.Equal(1L, served.Value!.GovernorId);
        Assert.Equal(3600, served.AgeSeconds);
    }

    [Fact]
    public async Task Refresh_with_no_usable_key_reports_it_and_keeps_the_copy()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        Gov.Block(TimeSpan.FromMinutes(5));
        var r = await _client.RefreshAsync(new PlayerResource("1", PlayerIdType.GovernorId), CallPriority.Interactive, null, default);
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal("no_key", r.ErrorCode);
        Assert.Equal(1, _inner.Player.Calls);
        Assert.NotNull(await _stored.GetAsync(PlayerKey("1")));
    }

    [Fact]
    public async Task Alliance_members_are_handed_back_but_neither_stored_nor_kept_in_memory()
    {
        _inner.AllianceMembers.Result = new(MightPulseStatus.Ok, new AllianceMembersDto { Members = [] }, AgeSeconds: 5);
        var res = new AllianceMembersResource(5, "AbC");

        var r = await _client.RefreshAsync(res, CallPriority.Background, null, default);
        Assert.Equal(MightPulseStatus.Ok, r.Status);
        Assert.IsType<AllianceMembersDto>(r.Value);
        Assert.Equal(0, (await _stored.StatsAsync()).Count);
        Assert.Equal(0, _cache.Count);
        _time.Advance(TimeSpan.FromMinutes(1)); // the call uses up the account's minute
        await _client.RefreshAsync(res, CallPriority.Background, null, default);
        Assert.Equal(2, _inner.AllianceMembers.Calls); // nothing kept, so each fetch is a call
    }

    [Fact]
    public async Task A_list_of_players_takes_one_request_per_player_from_the_account_and_its_free_follow_up_does_not()
    {
        static PlayersBatchResource List(int from) =>
            new([.. Enumerable.Range(from, 50).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto(), UpdateQueued: true);

        Assert.Equal(MightPulseStatus.Ok, (await _client.RefreshAsync(List(10_000), CallPriority.Background, null, default)).Status);
        var other = await _client.RefreshAsync(List(20_000), CallPriority.Background, null, default); // 100 of 60 a minute
        Assert.Equal((MightPulseStatus.QuotaExhausted, "no_room"), (other.Status, other.ErrorCode));
        Assert.Null(Gov.BlockedUntil); // refused here, so the account is not blocked for everyone else
        Assert.Equal(1, _inner.PlayersBatch.Calls);

        Assert.Equal(MightPulseStatus.Ok, (await _client.RefreshAsync(List(10_000), CallPriority.Background, null, default)).Status);
        Assert.Equal(2, _inner.PlayersBatch.Calls);
    }

    [Fact]
    public async Task Background_lists_of_players_leave_visitors_a_part_of_the_minute()
    {
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());
        var sent = await PlayerBatch.RefreshAsync(
            _client, _stored, [.. Enumerable.Range(10_000, 50).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture))], _time.GetUtcNow(), default);
        Assert.Empty(sent.NotSent);

        var more = await PlayerBatch.RefreshAsync(_client, _stored, ["1", "2", "3", "4", "5", "6", "7", "8"], _time.GetUtcNow(), default);
        Assert.Equal(["5", "6", "7", "8"], more.NotSent); // 54 of the 60 a minute, 90 %
        _inner.Player.Result = Ok();
        Assert.True((await _client.GetPlayerAsync("1")).IsOk);
    }

    [Theory]
    [InlineData(MightPulseStatus.QuotaExhausted)] // its day is used up
    [InlineData(MightPulseStatus.Unauthorized)]
    public async Task A_list_one_account_refuses_waits_for_another_that_only_needs_the_next_minute(MightPulseStatus refusal)
    {
        _store.Add(2, accountGroup: "other");
        await _pool.ReloadAsync();
        Pool(2).Observe(new(60, 0, _time.GetUtcNow().AddSeconds(30), 5000, 4000, _time.GetUtcNow().AddHours(5)));
        _inner.PlayersBatch.Enqueue(new(refusal, RetryAfter: TimeSpan.FromHours(5)));
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());

        var sent = await PlayerBatch.RefreshAsync(_client, _stored, ["1", "2"], _time.GetUtcNow(), default);
        Assert.Equal(["1", "2"], sent.NotSent);
        Assert.Equal(1, _inner.PlayersBatch.Calls);

        _time.Advance(TimeSpan.FromSeconds(31));
        Assert.Empty((await PlayerBatch.RefreshAsync(_client, _stored, ["1", "2"], _time.GetUtcNow(), default)).NotSent);
        Assert.Equal([1, 2], _factory.Requests.Select(x => x.KeyId));
    }

    [Fact]
    public async Task A_free_second_look_answered_with_a_short_429_waits_and_is_not_charged_to_another_account()
    {
        _store.Add(2, accountGroup: "other");
        await _pool.ReloadAsync();
        var list = new PlayersBatchResource(["1", "2"]);
        _inner.PlayersBatch.Enqueue(new(MightPulseStatus.Ok, new PlayersBatchDto(), UpdateQueued: true));
        _inner.PlayersBatch.Enqueue(new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(20)));
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());

        await _client.RefreshAsync(list, CallPriority.Background, null, default);
        var second = await _client.RefreshAsync(list, CallPriority.Background, null, default);
        Assert.Equal((MightPulseStatus.QuotaExhausted, "no_room"), (second.Status, second.ErrorCode)); // the crawler asks again later and goes on
        Assert.Equal([1, 1], _factory.Requests.Select(x => x.KeyId));
    }

    [Theory]
    [InlineData(null)] // the other account has only the visitors' reserve left
    [InlineData(MightPulseStatus.QuotaExhausted)] // it is refused for the day
    [InlineData(MightPulseStatus.Forbidden)] // it may not read this at all
    public async Task Background_work_waits_for_a_key_that_only_rests_after_failures(MightPulseStatus? other)
    {
        _store.Add(2, accountGroup: "other");
        await _pool.ReloadAsync();
        for (var i = 0; i < 5; i++)
            Brk.RecordFailure();
        Assert.True(Brk.IsOpen);
        if (other is { } refusal)
            _inner.PlayersBatch.Enqueue(new(refusal, RetryAfter: TimeSpan.FromHours(5)));
        else
            Pool(2).Observe(new(60, 50, _time.GetUtcNow().AddMinutes(1), 5000, 3000, _time.GetUtcNow().AddHours(5)));

        for (var i = 0; i < 2; i++)
        {
            var sent = await PlayerBatch.RefreshAsync(_client, _stored, ["1", "2"], _time.GetUtcNow(), default);
            Assert.Equal("circuit_open", sent.Result.ErrorCode);
            Assert.Equal(["1", "2"], sent.NotSent);
        }
        Assert.Equal(other is null ? 0 : 1, _inner.PlayersBatch.Calls);

        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.Empty((await PlayerBatch.RefreshAsync(_client, _stored, ["1", "2"], _time.GetUtcNow(), default)).NotSent);
        Assert.Equal(1, _factory.Requests[^1].KeyId);
    }

    [Fact]
    public async Task A_background_call_waiting_for_the_minute_is_told_apart_from_one_with_nothing_left_today()
    {
        var res = new KingdomResource(5);
        Gov.Observe(new(60, 0, _time.GetUtcNow().AddSeconds(30), 5000, 4000, _time.GetUtcNow().AddHours(5)));
        var minute = await _client.RefreshAsync(res, CallPriority.Background, null, default);
        Assert.Equal((MightPulseStatus.QuotaExhausted, "no_room"), (minute.Status, minute.ErrorCode));

        Gov.Observe(new(60, 0, _time.GetUtcNow().AddSeconds(30), 5000, 3000, _time.GetUtcNow().AddHours(5)));
        var day = await _client.RefreshAsync(res, CallPriority.Background, null, default); // only the visitors' reserve is left
        Assert.Equal((MightPulseStatus.QuotaExhausted, "no_key"), (day.Status, day.ErrorCode));
    }

    [Fact]
    public async Task Only_the_crawler_asks_MightPulse_to_wait_for_an_update()
    {
        _settings.Current = new SiteSettings { CrawlerWaitSeconds = 45 };
        _inner.Alliance.Result = new(MightPulseStatus.Ok, new AllianceDto());
        var res = new AllianceResource(5, "AbC");

        await _client.RefreshAsync(res, CallPriority.Background, null, default);
        using (ApiCallSource.Use(ApiCallSource.Crawler))
            await _client.RefreshAsync(res, CallPriority.Background, null, default);
        _settings.Current = new SiteSettings { CrawlerWaitSeconds = 0 };
        using (ApiCallSource.Use(ApiCallSource.Crawler))
            await _client.RefreshAsync(res, CallPriority.Background, null, default);

        Assert.Equal([null, 45, null], _factory.Waits);
    }

    [Fact]
    public async Task Refresh_dispatches_every_resource_kind()
    {
        _inner.Alliance.Result = new(MightPulseStatus.Ok, new AllianceDto());
        _inner.Kingdom.Result = new(MightPulseStatus.Ok, new KingdomDetailDto());
        _inner.Ranks.Result = new(MightPulseStatus.Ok, new RanksDto());
        _inner.PlayersBatch.Result = new(MightPulseStatus.Ok, new PlayersBatchDto());
        _inner.Kingdoms.Result = new(MightPulseStatus.Ok, new KingdomPage());
        _inner.KvkScores.Result = new(MightPulseStatus.Ok, new KvkScoresDto());
        _inner.Events.Result = new(MightPulseStatus.Ok, new KingdomEventsDto());
        _inner.Kvk.Result = new(MightPulseStatus.Ok, new KvkDto());
        _inner.KvkMatchups.Result = new(MightPulseStatus.Ok, new KvkMatchupsDto());

        MightPulseResource[] all =
        [
            new AllianceResource(5, "AbC"),
            new KingdomResource(5),
            new RanksResource(5, "kills"),
            new PlayersBatchResource(["1", "2"]),
            new KingdomsPageResource(1, 24),
            new KvkScoresResource(5),
            new EventsResource(5),
            new KvkResource(5),
            new KvkMatchupsResource(),
        ];
        foreach (var res in all)
        {
            var r = await _client.RefreshAsync(res, CallPriority.Background, 1, default);
            Assert.Equal(MightPulseStatus.Ok, r.Status);
            Assert.Equal(res.Key, r.ResourceKey);
        }

        Assert.Equal(all.Length, _factory.Requests.Count);
        Assert.All(_factory.Requests, x => Assert.Equal(30 * 60, x.MaxAgeSeconds)); // background accepts a 30-minute-old MightPulse copy
        Assert.Equal(all.Length, (await _stored.StatsAsync()).Count);
    }

    [Fact]
    public async Task A_429_with_retry_after_zero_does_not_retry_the_same_key_within_the_call()
    {
        _inner.Player.Result = new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.Zero);
        var r = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task A_follow_up_for_the_same_resource_sticks_to_the_same_key()
    {
        _store.Add(2, accountGroup: "other");
        await _pool.ReloadAsync();
        Pool(1).Observe(new RateLimitSnapshot(null, null, null, 10000, 100, null));
        Pool(2).Observe(new RateLimitSnapshot(null, null, null, 10000, 900, null));
        _inner.Player.Result = Ok();

        await _client.GetPlayerAsync("1", PlayerIncludes.Base);
        Pool(1).Observe(new RateLimitSnapshot(null, null, null, 10000, 9000, null)); // would win on quota alone
        _time.Advance(TimeSpan.FromMinutes(5));
        await _client.RefreshAsync(new PlayerResource("1", PlayerIdType.GovernorId), CallPriority.Interactive, null, default);

        Assert.Equal([2, 2], _factory.Requests.Select(x => x.KeyId));
    }

    private QuotaGovernor Pool(int keyId) => _pool.LeaseOf(keyId)!.Governor;

    [Fact]
    public async Task Cached_only_mode_never_calls_inner()
    {
        _inner.Player.Result = Ok();
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        var none = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, none.Status);
        Assert.Equal("cached_only", none.ErrorCode);
        Assert.Equal(0, _inner.Player.Calls);

        _settings.Current = new SiteSettings();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(20));
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        var stored = await NewInstance().GetPlayerAsync("1");
        Assert.True(stored.IsOk);
        Assert.True(stored.IsStale);
        Assert.Equal(1, _inner.Player.Calls);

        var refresh = await _client.RefreshAsync(new PlayerResource("1", PlayerIdType.GovernorId), CallPriority.Interactive, null, default);
        Assert.Equal("cached_only", refresh.ErrorCode);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task Quota_exhausted_with_no_stale_returns_QuotaExhausted()
    {
        Gov.Block(TimeSpan.FromMinutes(5));
        var r = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal(0, _inner.Player.Calls);
    }

    [Fact]
    public async Task Inner_429_blocks_governor_for_RetryAfter_and_keeps_the_stored_copy()
    {
        var res = new PlayerResource("1", PlayerIdType.GovernorId);
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(11));
        _inner.Player.Result = new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(90));
        var failed = await _client.RefreshAsync(res, CallPriority.Interactive, null, default);
        Assert.Equal(MightPulseStatus.QuotaExhausted, failed.Status);
        Assert.True((await _client.GetPlayerAsync("1")).IsOk);

        // Blocked: no further inner calls until RetryAfter elapses.
        await _client.RefreshAsync(res, CallPriority.Interactive, null, default);
        Assert.Equal(2, _inner.Player.Calls);
        _time.Advance(TimeSpan.FromSeconds(91));
        await _client.RefreshAsync(res, CallPriority.Interactive, null, default);
        Assert.Equal(3, _inner.Player.Calls);
    }

    [Fact]
    public async Task Inner_429_without_RetryAfter_blocks_for_60s()
    {
        _inner.Player.Result = new(MightPulseStatus.QuotaExhausted);
        var r = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        _time.Advance(TimeSpan.FromSeconds(59));
        await _client.GetPlayerAsync("1");
        Assert.Equal(1, _inner.Player.Calls);
        _time.Advance(TimeSpan.FromSeconds(2));
        await _client.GetPlayerAsync("1");
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Background_calls_respect_the_interactive_reserve()
    {
        Gov.Observe(new RateLimitSnapshot(120, 100, null, 10000, 2000, null));
        var bg = await _client.GetPlayerAsync("1", priority: CallPriority.Background);
        Assert.Equal(MightPulseStatus.QuotaExhausted, bg.Status);
        Assert.Equal(0, _inner.Player.Calls);
        _inner.Player.Result = Ok();
        var fg = await _client.GetPlayerAsync("1", priority: CallPriority.Interactive);
        Assert.True(fg.IsOk);
    }

    [Fact]
    public async Task Open_breaker_skips_inner_call()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("1");
        var sixth = await _client.GetPlayerAsync("1");
        Assert.Equal(5, _inner.Player.Calls);
        Assert.Equal(MightPulseStatus.Unavailable, sixth.Status);
    }

    [Fact]
    public async Task Half_open_trial_success_closes_breaker()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(3));
        _inner.Player.Result = Ok();
        Assert.True((await _client.GetPlayerAsync("2")).IsOk);
        Assert.False(Brk.IsOpen);
        Assert.True((await _client.GetPlayerAsync("3")).IsOk);
        Assert.Equal(7, _inner.Player.Calls);
    }

    [Fact]
    public async Task Open_breaker_still_serves_the_stored_copy()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("9");
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("1"); // the 5th failure opens the breaker
        Assert.True(Brk.IsOpen);
        var r = await NewInstance().GetPlayerAsync("9");
        Assert.True(r.IsOk);
        Assert.Equal(6, _inner.Player.Calls);
    }

    [Fact]
    public async Task NotFound_counts_as_breaker_success()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 4; i++)
            await _client.GetPlayerAsync("x");
        _inner.Player.Result = new(MightPulseStatus.NotFound);
        var a = await _client.GetPlayerAsync("1");
        var b = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.NotFound, a.Status);
        Assert.Equal(MightPulseStatus.NotFound, b.Status);
        Assert.Equal(5, _inner.Player.Calls); // the second NotFound came from the negative cache
        // The NotFound reset the failure streak, so one more failure does not open it.
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        await _client.GetPlayerAsync("1");
        Assert.False(Brk.IsOpen);
    }

    [Fact]
    public async Task Negative_cache_is_per_key_and_cleared_by_a_later_success()
    {
        _inner.Player.Enqueue(new(MightPulseStatus.NotFound));
        await _client.GetPlayerAsync("1");
        _inner.Player.Result = Ok();
        Assert.True((await _client.GetPlayerAsync("2")).IsOk); // other key: not affected
        Assert.Equal(2, _inner.Player.Calls);

        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.True((await _client.GetPlayerAsync("1")).IsOk); // negative entry expired, now found
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await _client.GetPlayerAsync("1")).IsOk); // served from the positive cache
        Assert.Equal(3, _inner.Player.Calls);
    }

    [Fact]
    public async Task Scores_unavailable_on_5xx_is_NotFound_and_never_opens_the_breaker()
    {
        var handler = new FakeHttpHandler();
        using var sp = BuildProvider(handler, _time);
        for (var i = 0; i < 6; i++)
        {
            handler.Enqueue(HttpStatusCode.ServiceUnavailable, "{\"ok\":false,\"error\":\"scores_unavailable\"}");
            var r = await sp.GetRequiredService<IMightPulseClient>().GetKvkScoresAsync(100 + i);
            Assert.Equal(MightPulseStatus.NotFound, r.Status);
        }
        Assert.False(Assert.Single(sp.GetRequiredService<ApiKeyPool>().Snapshot()).BreakerOpen);
    }

    [Fact]
    public async Task Pending_passes_through_uncached()
    {
        _inner.Player.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(5));
        var a = await _client.GetPlayerAsync("1");
        await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.Pending, a.Status);
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Usage_is_never_cached()
    {
        _inner.Usage.Result = new(MightPulseStatus.Ok, new UsageDto());
        await _client.GetUsageAsync();
        await _client.GetUsageAsync();
        Assert.Equal(2, _inner.Usage.Calls);
    }

    [Fact]
    public async Task Batch_over_50_ids_throws()
    {
        var ids = Enumerable.Range(1, 51).Select(i => i.ToString()).ToList();
        await Assert.ThrowsAsync<ArgumentException>(() => _client.GetPlayersAsync(ids));
        Assert.Equal(0, _inner.PlayersBatch.Calls);
    }

    [Fact]
    public async Task Clear_empties_cache()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        Assert.Equal(1, _cache.Count);
        _cache.Clear();
        Assert.Equal(0, _cache.Count);
        Assert.True((await _client.GetPlayerAsync("1")).IsOk); // refilled from the stored copy
        Assert.Equal(1, _inner.Player.Calls);
        Assert.Equal(1, _cache.Count);
    }

    [Fact]
    public async Task Usage_bypasses_cached_only_governor_and_breaker()
    {
        _inner.Usage.Result = new(MightPulseStatus.Ok, new UsageDto());
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("1");
        Assert.True(Brk.IsOpen);
        Gov.Block(TimeSpan.FromHours(1));
        _settings.Current = new SiteSettings { CachedOnlyMode = true };

        var r = await _client.GetUsageAsync();
        Assert.True(r.IsOk);
        Assert.Equal(1, _inner.Usage.Calls);
    }

    [Fact]
    public async Task Usage_unavailable_does_not_change_breaker_state()
    {
        _inner.Usage.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 10; i++)
            await _client.GetUsageAsync();
        Assert.False(Brk.IsOpen);
        Assert.Equal(10, _inner.Usage.Calls);

        // And success does not reset a failure streak.
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 4; i++)
            await _client.GetPlayerAsync("1");
        _inner.Usage.Result = new(MightPulseStatus.Ok, new UsageDto());
        await _client.GetUsageAsync();
        await _client.GetPlayerAsync("1");
        Assert.True(Brk.IsOpen);
    }

    [Fact]
    public async Task Cancelled_half_open_trial_is_aborted_and_next_call_goes_through()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(3));

        using var cts = new CancellationTokenSource();
        _settings.OnGet = cts.Cancel; // the caller gives up once the call is on its way, after the stored-copy read
        _inner.Player.Throws = new OperationCanceledException(cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.GetPlayerAsync("2", ct: cts.Token));

        _settings.OnGet = null;
        _inner.Player.Throws = null;
        _inner.Player.Result = Ok();
        var r = await _client.GetPlayerAsync("3");
        Assert.True(r.IsOk);
        Assert.Equal(7, _inner.Player.Calls);
    }

    [Fact]
    public async Task Other_inner_exception_records_failure_and_rethrows()
    {
        _inner.Player.Throws = new InvalidOperationException("boom");
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<InvalidOperationException>(() => _client.GetPlayerAsync("1"));
        Assert.True(Brk.IsOpen);
    }

    [Fact]
    public async Task All_keys_blocked_serves_stored_copy_with_QuotaExhausted()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(11));
        Gov.Block(TimeSpan.FromMinutes(5));

        var stored = await _client.GetPlayerAsync("1");
        Assert.True(stored.IsOk);
        Assert.True(stored.IsStale);

        var cold = await _client.GetPlayerAsync("2");
        Assert.Equal(MightPulseStatus.QuotaExhausted, cold.Status);
        Assert.Equal("no_key", cold.ErrorCode);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task No_keys_at_all_is_QuotaExhausted_no_key()
    {
        var empty = new ApiKeyPool(new FakeApiKeyStore(), _time);
        var client = new ResilientMightPulseClient(_factory, empty, _cache, _stored, _settings, _time);
        var r = await client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal("no_key", r.ErrorCode);
        Assert.Equal(0, _inner.Player.Calls);
    }

    [Fact]
    public async Task A_429_on_one_key_fails_over_to_the_next_key_in_the_same_call()
    {
        _store.Add(2, accountGroup: "other");
        await _pool.ReloadAsync();
        _inner.Player.Enqueue(new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(30)));
        _inner.Player.Result = Ok();

        var r = await _client.GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.Equal(2, _inner.Player.Calls);
        Assert.Equal(2, _factory.Requests.Select(x => x.KeyId).Distinct().Count());
        Assert.All(_factory.Requests, x => Assert.Null(x.MaxAgeSeconds));
    }

    [Fact]
    public async Task A_429_does_not_retry_another_key_on_the_same_account()
    {
        _store.Add(2);
        await _pool.ReloadAsync();
        _inner.Player.Result = new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(30));

        var result = await _client.GetPlayerAsync("1");

        Assert.Equal(MightPulseStatus.QuotaExhausted, result.Status);
        Assert.Single(_factory.Requests);
    }

    [Fact]
    public async Task Usage_uses_the_first_key_without_lease_accounting()
    {
        _inner.Usage.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 10; i++)
            await _client.GetUsageAsync();
        Assert.False(Assert.Single(_pool.Snapshot()).BreakerOpen);
        Assert.Equal(1, _factory.Requests.Select(x => x.KeyId).Distinct().Single());
    }

    [Fact]
    public async Task Usage_with_no_keys_is_QuotaExhausted_no_key()
    {
        var client = new ResilientMightPulseClient(
            _factory,
            new ApiKeyPool(new FakeApiKeyStore(), _time),
            _cache,
            _stored,
            _settings,
            _time
        );
        var r = await client.GetUsageAsync();
        Assert.Equal("no_key", r.ErrorCode);
    }

    // ---- DI wiring (R7d) ----

    private ServiceProvider BuildProvider(FakeHttpHandler handler, FakeTimeProvider time)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<ISiteSettingsService>(new FakeSettings());
        services.AddSingleton(_db);
        services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1, "k"));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["MightPulse:ApiKey"] = "k" })
            .Build();
        services.AddMightPulse(config);
        services.AddHttpClient(MightPulseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddSingleton<Kingshot_Utils.MightPulse.Site.IMightPulseSiteSource>(new SkippingSiteSource()); // never the real website
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Rate_limit_headers_seen_through_resolved_client_reach_the_keys_governor()
    {
        var handler = new FakeHttpHandler();
        using var sp = BuildProvider(handler, _time);
        for (var i = 1; i <= 3; i++)
        {
            var n = i;
            handler.Enqueue(HttpStatusCode.OK, "{}", r => r.Headers.Add("X-RateLimit-Remaining-Day", (5000 - n).ToString()));
            var client = sp.GetRequiredService<IMightPulseClient>(); // a fresh instance each time
            await client.GetUsageAsync();
            Assert.Equal(5000 - n, Assert.Single(sp.GetRequiredService<ApiKeyPool>().Snapshot()).Latest!.RemainingDay);
        }
    }

    [Fact]
    public void Singletons_are_shared_and_client_is_resilient_decorator()
    {
        using var sp = BuildProvider(new FakeHttpHandler(), _time);
        Assert.IsType<ResilientMightPulseClient>(sp.GetRequiredService<IMightPulseClient>());
        Assert.Same(sp.GetRequiredService<IMightPulseClient>(), sp.GetRequiredService<IMightPulseRefresher>());
        Assert.Same(sp.GetRequiredService<StoredResourceStore>(), sp.GetRequiredService<StoredResourceStore>());
        Assert.Same(sp.GetRequiredService<MightPulseCache>(), sp.GetRequiredService<MightPulseCache>());
        Assert.Same(sp.GetRequiredService<ApiKeyPool>(), sp.GetRequiredService<ApiKeyPool>());
    }

    private sealed class CapturingLoggerProvider : Microsoft.Extensions.Logging.ILoggerProvider
    {
        public List<string> Lines { get; } = new();

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new L(this);

        public void Dispose() { }

        private sealed class L(CapturingLoggerProvider p) : Microsoft.Extensions.Logging.ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

            public void Log<TState>(
                Microsoft.Extensions.Logging.LogLevel logLevel,
                Microsoft.Extensions.Logging.EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                var text = formatter(state, exception);
                if (state is IEnumerable<KeyValuePair<string, object?>> kvs)
                    text += " " + string.Join(" ", kvs.Select(kv => $"{kv.Key}={kv.Value}"));
                lock (p.Lines)
                    p.Lines.Add(text);
            }
        }
    }

    [Fact]
    public async Task Authorization_header_is_never_logged()
    {
        var provider = new CapturingLoggerProvider();
        var handler = new FakeHttpHandler().Enqueue(HttpStatusCode.OK, "{}");
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Trace).AddProvider(provider));
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton<ISiteSettingsService>(new FakeSettings());
        services.AddSingleton(_db);
        services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1, "SECRET-KEY-123"));
        services.AddMightPulse(
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["MightPulse:BaseUrl"] = "https://api.example.test/v1" })
                .Build()
        );
        services.AddHttpClient(MightPulseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddSingleton<Kingshot_Utils.MightPulse.Site.IMightPulseSiteSource>(new SkippingSiteSource()); // never the real website
        using var sp = services.BuildServiceProvider();

        await sp.GetRequiredService<IMightPulseClient>().GetUsageAsync();

        string[] lines;
        lock (provider.Lines)
            lines = provider.Lines.ToArray();
        Assert.Contains(lines, l => l.Contains("Authorization")); // the header is logged, but redacted
        Assert.DoesNotContain(lines, l => l.Contains("SECRET-KEY-123"));
    }

    // ---- DC-4: a saved copy stands in when live data cannot run ----

    private async Task SaveCopyAsync(int ageSeconds = 600)
    {
        _inner.Player.Result = new(MightPulseStatus.Ok, new PlayerDto(), AgeSeconds: ageSeconds);
        await _client.GetPlayerAsync("1");
    }

    [Fact]
    public async Task Saved_copy_is_marked_paused_in_cached_only_mode_from_memory_and_store_without_a_call()
    {
        await SaveCopyAsync();
        _time.Advance(TimeSpan.FromHours(3));
        _settings.Current = new SiteSettings { CachedOnlyMode = true };

        foreach (var r in new[] { await _client.GetPlayerAsync("1"), await NewInstance().GetPlayerAsync("1") })
        {
            Assert.True(r.IsOk);
            Assert.True(r.IsStale);
            Assert.Equal("saved:paused", r.ErrorCode);
            Assert.Equal(3 * 3600 + 600, r.AgeSeconds);
            Assert.NotNull(r.DataTime);
        }

        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task Saved_copy_is_marked_limit_with_no_key_and_busy_with_the_breaker_open()
    {
        await SaveCopyAsync();
        Gov.Block(TimeSpan.FromMinutes(5));
        var limit = await NewInstance().GetPlayerAsync("1");
        Assert.True(limit.IsOk);
        Assert.Equal("saved:limit", limit.ErrorCode);
        _time.Advance(TimeSpan.FromMinutes(6));

        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++)
            await _client.GetPlayerAsync("x" + i);
        Assert.True(Brk.IsOpen);
        var busy = await NewInstance().GetPlayerAsync("1");
        Assert.True(busy.IsOk);
        Assert.Equal("saved:busy", busy.ErrorCode);
    }

    [Fact]
    public async Task Saved_copy_older_than_the_limit_is_unavailable_with_too_old()
    {
        await SaveCopyAsync();
        _settings.Current = new SiteSettings { CachedOnlyMode = true, SavedCopyMaxAgeDays = 30 };
        _time.Advance(TimeSpan.FromDays(31));

        var r = await NewInstance().GetPlayerAsync("1");

        Assert.Equal(MightPulseStatus.Unavailable, r.Status);
        Assert.Null(r.Value);
        Assert.Equal("saved:too-old", r.ErrorCode);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task Saved_copy_setting_off_keeps_the_old_behaviour_with_no_code_and_no_age_limit()
    {
        await SaveCopyAsync();
        _settings.Current = new SiteSettings { CachedOnlyMode = true, SavedCopyFallback = false, SavedCopyMaxAgeDays = 1 };
        _time.Advance(TimeSpan.FromDays(60));

        var r = await NewInstance().GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.True(r.IsStale);
        Assert.Null(r.ErrorCode);
    }

    [Fact]
    public async Task No_saved_copy_still_returns_the_quota_error_without_a_call()
    {
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        var r = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal("cached_only", r.ErrorCode);
        Assert.Equal(0, _inner.Player.Calls);
    }

    [Fact]
    public async Task A_normal_day_serves_the_stored_copy_without_a_saved_code()
    {
        await SaveCopyAsync();
        var r = await NewInstance().GetPlayerAsync("1");
        Assert.False(r.IsStale);
        Assert.Null(r.ErrorCode);
    }

    [Theory]
    [InlineData(MightPulseStatus.QuotaExhausted, "cached_only", "paused")]
    [InlineData(MightPulseStatus.Unavailable, "api_off", "paused")]
    [InlineData(MightPulseStatus.QuotaExhausted, "no_key", "limit")]
    [InlineData(MightPulseStatus.QuotaExhausted, "http_429", "limit")]
    [InlineData(MightPulseStatus.Unavailable, "timeout", "slow")]
    [InlineData(MightPulseStatus.Unavailable, "circuit_open", "busy")]
    [InlineData(MightPulseStatus.Unavailable, "busy", "busy")]
    [InlineData(MightPulseStatus.Unavailable, "http_503", "busy")]
    [InlineData(MightPulseStatus.LookupFailed, null, "busy")]
    [InlineData(MightPulseStatus.Unavailable, "bot", null)]
    [InlineData(MightPulseStatus.Unavailable, "stored_only", null)]
    [InlineData(MightPulseStatus.NotFound, null, null)]
    [InlineData(MightPulseStatus.Pending, "fetching", null)]
    [InlineData(MightPulseStatus.Ok, null, null)]
    public void Failure_codes_map_to_a_saved_copy_reason(MightPulseStatus status, string? code, string? reason) =>
        Assert.Equal(reason, SavedCopyPolicy.ReasonFor(status, code));
}
