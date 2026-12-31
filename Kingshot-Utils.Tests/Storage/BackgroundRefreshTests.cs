using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class BackgroundRefreshTests : IClassFixture<SiteFactory>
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

    private sealed class RecordingRefresher : IMightPulseRefresher
    {
        public List<(string Key, CallPriority Priority, long? User)> Calls { get; } = [];
        public TaskCompletionSource<bool> Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public MightPulseStatus Status { get; init; } = MightPulseStatus.Ok;

        /// <summary>How many more players fit this minute; more than that is refused without a call. Null: everything fits.</summary>
        public int? Room { get; set; }

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            if (Room is { } room && r is PlayersBatchResource or PlayerResource)
            {
                var players = r is PlayersBatchResource b ? b.Ids.Count : 1;
                if (players > room)
                    return Task.FromResult(new MightPulseResult<object>(MightPulseStatus.QuotaExhausted, ErrorCode: "no_room"));
                Room = room - players;
            }
            lock (Calls)
                Calls.Add((r.Key, p, userId));
            Done.TrySetResult(true);
            return Task.FromResult(new MightPulseResult<object>(Status));
        }
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(T0);
    private readonly FakeSettings _settings = new();
    private readonly StoredResourceStore _stored;
    private readonly ResilientMightPulseClient _client;
    private readonly BackgroundRefreshQueue _queue;

    public BackgroundRefreshTests(SiteFactory site)
    {
        _queue = new BackgroundRefreshQueue(() => new RecordingRefresher(), null, _time);
        var db = site.Services.GetRequiredService<IMySqlDb>();
        db.ExecuteAsync("DELETE FROM stored_resources").GetAwaiter().GetResult();
        _stored = new StoredResourceStore(db);
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        pool.ReloadAsync().GetAwaiter().GetResult();
        _client = new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(new FakeMightPulseClient()),
            pool,
            new MightPulseCache(_time),
            _stored,
            _settings,
            _time,
            null,
            _queue
        );
    }

    private Task Store(string id, TimeSpan age) =>
        _stored.SaveAsync(
            new StoredCopy(
                new PlayerResource(id, PlayerIdType.GovernorId).Key,
                JsonSerializer.Serialize(new PlayerDto(), MightPulseJson.Options),
                MightPulseStatus.Ok,
                _time.GetUtcNow() - age,
                0,
                null,
                null
            )
        );

    [Fact]
    public async Task Viewing_copy_older_than_auto_refresh_age_enqueues_once()
    {
        await Store("183828662", TimeSpan.FromHours(25));
        await Store("183828663", TimeSpan.FromHours(23));

        Assert.True((await _client.GetPlayerAsync("183828662")).IsOk);
        Assert.True((await _client.GetPlayerAsync("183828662")).IsOk); // memory hit: already queued
        Assert.True((await _client.GetPlayerAsync("183828663")).IsOk); // fresh enough

        Assert.Equal(1, _queue.PendingCount);
        Assert.False(_queue.TryEnqueue(new PlayerResource("183828662", PlayerIdType.GovernorId)));
    }

    private async Task RunConsumerOnce(BackgroundRefreshQueue q)
    {
        await q.StartAsync(CancellationToken.None);
        try
        {
            await Eventually.UntilAsync(() => q.PendingCount == 0);
        }
        finally
        {
            await q.StopAsync(CancellationToken.None);
        }
        Assert.Equal(0, q.PendingCount);
    }

    [Theory]
    [InlineData(MightPulseStatus.Unavailable)]
    [InlineData(MightPulseStatus.NotFound)]
    public async Task Failed_or_empty_refresh_is_not_requeued_within_cooldown_but_is_after(MightPulseStatus outcome)
    {
        var refresher = new RecordingRefresher { Status = outcome };
        var q = new BackgroundRefreshQueue(() => refresher, null, _time);
        var client = ClientWith(q);
        await Store("183828662", TimeSpan.FromHours(25));

        await client.GetPlayerAsync("183828662");
        Assert.Equal(1, q.PendingCount);
        await RunConsumerOnce(q);
        Assert.Single(refresher.Calls);

        _time.Advance(TimeSpan.FromHours(23));
        await client.GetPlayerAsync("183828662");
        Assert.Equal(0, q.PendingCount); // inside the 24 h cooldown

        _time.Advance(TimeSpan.FromHours(2));
        await client.GetPlayerAsync("183828662");
        Assert.Equal(1, q.PendingCount);
    }

    [Fact]
    public async Task Fetched_recently_with_a_large_reported_age_is_not_refreshed_on_view()
    {
        await _stored.SaveAsync(
            new StoredCopy(
                new PlayerResource("183828662", PlayerIdType.GovernorId).Key,
                JsonSerializer.Serialize(new PlayerDto(), MightPulseJson.Options),
                MightPulseStatus.Ok,
                _time.GetUtcNow() - TimeSpan.FromHours(1),
                (int)TimeSpan.FromDays(100).TotalSeconds,
                null,
                null
            )
        );

        await _client.GetPlayerAsync("183828662");
        await _client.GetPlayerAsync("183828662");

        Assert.Equal(0, _queue.PendingCount);
    }

    private ResilientMightPulseClient ClientWith(BackgroundRefreshQueue q)
    {
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        pool.ReloadAsync().GetAwaiter().GetResult();
        return new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(new FakeMightPulseClient()),
            pool,
            new MightPulseCache(_time),
            _stored,
            _settings,
            _time,
            null,
            q
        );
    }

    [Fact]
    public async Task Auto_refresh_age_zero_never_enqueues()
    {
        _settings.Current = new SiteSettings { AutoRefreshAgeHours = 0 };
        await Store("183828662", TimeSpan.FromDays(400));

        Assert.True((await _client.GetPlayerAsync("183828662")).IsOk);

        Assert.Equal(0, _queue.PendingCount);
    }

    [Fact]
    public void Queue_drops_duplicates_and_stops_at_capacity()
    {
        var q = new BackgroundRefreshQueue(() => new RecordingRefresher());
        Assert.True(q.TryEnqueue(new KingdomResource(1)));
        Assert.False(q.TryEnqueue(new KingdomResource(1)));
        for (var kid = 2; kid <= 500; kid++)
            Assert.True(q.TryEnqueue(new KingdomResource(kid)));
        Assert.False(q.TryEnqueue(new KingdomResource(501)));
        Assert.Equal(500, q.PendingCount);
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(1, 0)]
    public async Task Players_there_was_no_room_for_are_queued_again_by_the_next_view(int count, int room)
    {
        var refresher = new RecordingRefresher { Room = room };
        var q = new BackgroundRefreshQueue(() => refresher, null, _time, _settings, _stored);
        var players = Enumerable.Range(1, count).Select(i => new PlayerResource($"900{i}", PlayerIdType.GovernorId)).ToList();
        foreach (var p in players)
            Assert.True(q.TryEnqueue(p, TimeSpan.FromHours(72)));
        await q.StartAsync(default);
        try
        {
            Assert.True(await Eventually.UntilAsync(() => q.PendingCount == 0));
        }
        finally
        {
            await q.StopAsync(default);
        }

        var asked = refresher.Calls.SelectMany(c => c.Key.Split(':')[^1].Split(',')).ToHashSet();
        Assert.Equal(room, asked.Count);
        foreach (var p in players)
            Assert.Equal(!asked.Contains(p.Id), q.TryEnqueue(p, TimeSpan.FromHours(72))); // only what was really asked for has to wait
    }

    [Fact]
    public async Task Consumer_refreshes_with_background_priority_and_no_user()
    {
        var refresher = new RecordingRefresher();
        var q = new BackgroundRefreshQueue(() => refresher);
        await q.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(q.TryEnqueue(new KingdomResource(7)));
            await refresher.Done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            await q.StopAsync(CancellationToken.None);
        }

        var call = Assert.Single(refresher.Calls);
        Assert.Equal("kingdom:7", call.Key);
        Assert.Equal(CallPriority.Background, call.Priority);
        Assert.Null(call.User);
    }
}
