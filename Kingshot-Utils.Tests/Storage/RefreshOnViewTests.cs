using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class RefreshOnViewTests : IClassFixture<SiteFactory>
{
    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } =
            new()
            {
                RefreshOnView = true,
                RefreshHotViews = 3,
                RefreshHotMinutes = 60,
                RefreshWarmDays = 7,
                RefreshWarmHours = 6,
                AutoRefreshAgeHours = 72,
                AutoRefreshBatchSeconds = 0,
                BackgroundMaxCallsPerDay = 1000,
            };

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingRefresher : IMightPulseRefresher
    {
        public List<string> Keys { get; } = [];

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            lock (Keys)
                Keys.Add(r.Key);
            object? value = r is PlayersBatchResource b
                ? new PlayersBatchDto
                {
                    Ok = true,
                    Players = b
                        .Ids.Select(id => new PlayerDto
                        {
                            GovernorId = long.Parse(id),
                            Player = new PlayerBaseDto { NickName = "n" + id },
                        })
                        .ToList(),
                }
                : null;
            return Task.FromResult(new MightPulseResult<object>(MightPulseStatus.Ok, value));
        }
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(T0);
    private readonly FakeSettings _settings = new();
    private readonly IMySqlDb _db;
    private readonly StoredResourceStore _stored;
    private readonly ResourceViews _views;
    private readonly BackgroundRefreshQueue _queue;
    private readonly FakeMightPulseClient _api = new();
    private readonly HttpContextAccessor _http = new() { HttpContext = new DefaultHttpContext() };
    private readonly ResilientMightPulseClient _client;

    public RefreshOnViewTests(SiteFactory site)
    {
        _db = site.Services.GetRequiredService<IMySqlDb>();
        _db.ExecuteAsync("DELETE FROM stored_resources; DELETE FROM resource_views; DELETE FROM api_calls").GetAwaiter().GetResult();
        _stored = new StoredResourceStore(_db);
        _views = new ResourceViews(_db, _time);
        _queue = new BackgroundRefreshQueue(() => new RecordingRefresher(), null, _time);
        var pool = new ApiKeyPool(new FakeApiKeyStore().Add(1), _time);
        pool.ReloadAsync().GetAwaiter().GetResult();
        _client = new ResilientMightPulseClient(
            new FakeMightPulseClientFactory(_api),
            pool,
            new MightPulseCache(_time),
            _stored,
            _settings,
            _time,
            null,
            _queue,
            null,
            _views,
            _http
        );
        UserAgent("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
    }

    private void UserAgent(string ua) => _http.HttpContext!.Request.Headers.UserAgent = ua;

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
    public async Task A_rarely_viewed_copy_waits_for_the_cold_age_but_a_popular_one_refreshes_after_an_hour()
    {
        await Store("11111111", TimeSpan.FromHours(2));
        await _client.GetPlayerAsync("11111111");
        Assert.Equal(0, _queue.PendingCount); // one view: rarely viewed, 72 h allowed

        await _client.GetPlayerAsync("11111111");
        Assert.Equal(0, _queue.PendingCount); // two views: recent, 6 h allowed

        await _client.GetPlayerAsync("11111111");
        Assert.Equal(1, _queue.PendingCount); // three views in 24 h: popular, 2 h > 60 min
    }

    [Fact]
    public async Task A_stored_only_view_never_queues_a_refresh()
    {
        await Store("88888888", TimeSpan.FromDays(10));
        using (StoredOnly.Use())
        {
            for (var view = 0; view < 5; view++)
                Assert.Equal(MightPulseStatus.Ok, (await _client.GetPlayerAsync("88888888")).Status);
        }

        Assert.Equal(0, _queue.PendingCount);

        // The same views outside the scope do queue it, so the check above is not passing for another reason.
        for (var view = 0; view < 5; view++)
            await _client.GetPlayerAsync("88888888");
        Assert.Equal(1, _queue.PendingCount);
    }

    [Fact]
    public async Task Views_are_saved_and_count_after_a_restart()
    {
        await _views.FlushAsync();
        _views.Record("player:governor:22222222");
        _views.Record("player:governor:22222222");
        await _views.FlushAsync();
        var fresh = new ResourceViews(_db, _time);
        Assert.Equal(ViewTier.Warm, await fresh.TierAsync("player:governor:22222222", _settings.Current));
        fresh.Record("player:governor:22222222");
        Assert.Equal(ViewTier.Hot, await fresh.TierAsync("player:governor:22222222", _settings.Current));
        Assert.Equal(ViewTier.Cold, await fresh.TierAsync("player:governor:33333333", _settings.Current));

        _time.Advance(TimeSpan.FromDays(8)); // outside the 7-day window
        Assert.Equal(ViewTier.Cold, await new ResourceViews(_db, _time).TierAsync("player:governor:22222222", _settings.Current));
    }

    [Fact]
    public async Task Cold_age_zero_never_refreshes_rarely_viewed_copies_and_the_switch_turns_it_all_off()
    {
        _settings.Current = _settings.Current with { AutoRefreshAgeHours = 0 };
        await Store("44444444", TimeSpan.FromDays(30));
        await _client.GetPlayerAsync("44444444");
        Assert.Equal(0, _queue.PendingCount);

        _settings.Current = _settings.Current with { RefreshOnView = false, AutoRefreshAgeHours = 72 };
        await Store("55555555", TimeSpan.FromDays(30));
        await _client.GetPlayerAsync("55555555");
        Assert.Equal(0, _queue.PendingCount);
    }

    [Fact]
    public async Task Bots_do_not_trigger_refreshes_or_live_lookups_unless_allowed()
    {
        UserAgent("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)");
        await Store("66666666", TimeSpan.FromDays(30));
        await _client.GetPlayerAsync("66666666");
        Assert.Equal(0, _queue.PendingCount);

        var unknown = await _client.GetPlayerAsync("77777777");
        Assert.Equal("bot", unknown.ErrorCode);
        Assert.Equal(0, _api.TotalCalls);

        _settings.Current = _settings.Current with { BotsMayFetchLive = true, BotsTriggerRefresh = true };
        _api.Player.Result = new(MightPulseStatus.Ok, new PlayerDto { GovernorId = 77777777 });
        Assert.True((await _client.GetPlayerAsync("77777777")).IsOk);
        Assert.Equal(1, _api.TotalCalls);
        await Store("88888888", TimeSpan.FromDays(30));
        await _client.GetPlayerAsync("88888888");
        Assert.Equal(1, _queue.PendingCount);
    }

    [Fact]
    public async Task The_home_kingdom_is_left_to_the_home_job()
    {
        _settings.Current = _settings.Current with { HomeKingdomId = 42, HomeAllianceTag = "ABC" };
        await _stored.SaveAsync(
            new StoredCopy(
                "kingdom:42",
                JsonSerializer.Serialize(new KingdomDetailDto(), MightPulseJson.Options),
                MightPulseStatus.Ok,
                T0.AddDays(-30),
                0,
                null,
                null
            )
        );
        await _client.GetKingdomAsync(42, true);
        Assert.Equal(0, _queue.PendingCount);
    }

    [Fact]
    public async Task Waiting_players_are_fetched_50_per_call_and_stored_one_by_one()
    {
        var refresher = new RecordingRefresher();
        var settings = new FakeSettings { Current = _settings.Current with { AutoRefreshBatchSeconds = 1 } };
        var queue = new BackgroundRefreshQueue(() => refresher, null, _time, settings, _stored, new ApiCallLog(_db, settings, _time, new SummaryCache(_time)));
        for (var i = 0; i < 3; i++)
            Assert.True(queue.TryEnqueue(new PlayerResource($"9000000{i}", PlayerIdType.GovernorId)));
        Assert.True(queue.TryEnqueue(new KingdomResource(7)));

        await queue.StartAsync(CancellationToken.None);
        try
        {
            await Eventually.UntilAsync(() => queue.PendingCount == 0);
        }
        finally
        {
            await queue.StopAsync(CancellationToken.None);
        }

        Assert.Equal(["players:90000000,90000001,90000002", "kingdom:7"], refresher.Keys);
        Assert.NotNull(await _stored.GetAsync("player:governor:90000001"));
    }

    [Fact]
    public async Task Background_refresh_stops_at_the_daily_budget()
    {
        var refresher = new RecordingRefresher();
        var settings = new FakeSettings { Current = _settings.Current with { BackgroundMaxCallsPerDay = 1 } };
        await _db.ExecuteAsync(
            "INSERT INTO api_calls (utc, source, kind, resource_key, status) VALUES (UTC_TIMESTAMP(6), 'home', 'kingdom', 'kingdom:1', 'Ok')"
        );
        var queue = new BackgroundRefreshQueue(
            () => refresher,
            null,
            _time,
            settings,
            _stored,
            new ApiCallLog(_db, settings, TimeProvider.System, new SummaryCache(TimeProvider.System))
        );
        Assert.True(queue.TryEnqueue(new KingdomResource(8)));

        await queue.StartAsync(CancellationToken.None);
        try
        {
            await Eventually.UntilAsync(() => queue.PendingCount == 0);
        }
        finally
        {
            await queue.StopAsync(CancellationToken.None);
        }

        Assert.Empty(refresher.Keys);
    }
}
