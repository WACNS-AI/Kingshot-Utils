using System.Net;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class ResilientMightPulseClientTests
{
    private sealed class FakeSettings : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = new();
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);
        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) { Current = settings; return Task.CompletedTask; }
    }

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeMightPulseClient _inner = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeApiKeyStore _store = new FakeApiKeyStore().Add(1);
    private readonly FakeMightPulseClientFactory _factory;
    private readonly ApiKeyPool _pool;
    private readonly MightPulseCache _cache;
    private readonly ResilientMightPulseClient _client;

    private QuotaGovernor Gov => _pool.LeaseOf(1)!.Governor;
    private CircuitBreaker Brk => _pool.LeaseOf(1)!.Breaker;

    public ResilientMightPulseClientTests()
    {
        _factory = new FakeMightPulseClientFactory(_inner);
        _pool = new ApiKeyPool(_store, _time);
        _pool.ReloadAsync().GetAwaiter().GetResult();
        _cache = new MightPulseCache(_time);
        _client = new ResilientMightPulseClient(_factory, _pool, _cache, _settings, _time);
    }

    private static MightPulseResult<PlayerDto> Ok() => new(MightPulseStatus.Ok, new PlayerDto());

    [Fact]
    public async Task Second_call_within_ttl_hits_cache()
    {
        _inner.Player.Result = Ok();
        var a = await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(9));
        var b = await _client.GetPlayerAsync("1");
        Assert.Equal(1, _inner.Player.Calls);
        Assert.True(a.IsOk);
        Assert.True(b.IsOk);
        Assert.False(b.IsStale);
    }

    [Fact]
    public async Task Different_arguments_use_different_cache_keys()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        await _client.GetPlayerAsync("2");
        await _client.GetPlayerAsync("1", PlayerIncludes.All);
        Assert.Equal(3, _inner.Player.Calls);
    }

    [Fact]
    public async Task Expired_ttl_refetches()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(11));
        await _client.GetPlayerAsync("1");
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Unavailable_returns_stale_copy_flagged_IsStale()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(11));
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        var r = await _client.GetPlayerAsync("1");
        Assert.True(r.IsOk);
        Assert.True(r.IsStale);
        Assert.Equal(11 * 60, r.AgeSeconds);
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Stale_copy_expires_after_24_hours()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromHours(25));
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        var r = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.Unavailable, r.Status);
    }

    [Fact]
    public async Task Cached_only_mode_never_calls_inner()
    {
        _inner.Player.Result = Ok();
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        var none = await _client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, none.Status);
        Assert.Equal(0, _inner.Player.Calls);

        _settings.Current = new SiteSettings();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(20));
        _settings.Current = new SiteSettings { CachedOnlyMode = true };
        var stale = await _client.GetPlayerAsync("1");
        Assert.True(stale.IsOk && stale.IsStale);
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
    public async Task Inner_429_blocks_governor_for_RetryAfter_and_returns_stale()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(11));
        _inner.Player.Result = new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(90));
        var r = await _client.GetPlayerAsync("1");
        Assert.True(r.IsOk && r.IsStale);

        // Blocked: no further inner calls until RetryAfter elapses.
        await _client.GetPlayerAsync("1");
        Assert.Equal(2, _inner.Player.Calls);
        _time.Advance(TimeSpan.FromSeconds(91));
        await _client.GetPlayerAsync("1");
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
        for (var i = 0; i < 5; i++) await _client.GetPlayerAsync("1");
        var sixth = await _client.GetPlayerAsync("1");
        Assert.Equal(5, _inner.Player.Calls);
        Assert.Equal(MightPulseStatus.Unavailable, sixth.Status);
    }

    [Fact]
    public async Task Half_open_trial_success_closes_breaker()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++) await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(3));
        _inner.Player.Result = Ok();
        Assert.True((await _client.GetPlayerAsync("2")).IsOk);
        Assert.False(Brk.IsOpen);
        Assert.True((await _client.GetPlayerAsync("3")).IsOk);
        Assert.Equal(7, _inner.Player.Calls);
    }

    [Fact]
    public async Task Open_breaker_returns_stale_when_available()
    {
        _inner.Player.Result = Ok();
        await _client.GetPlayerAsync("9");
        _time.Advance(TimeSpan.FromMinutes(11));
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 4; i++) await _client.GetPlayerAsync("1");
        await _client.GetPlayerAsync("1"); // 5th failure opens the breaker
        var r = await _client.GetPlayerAsync("9");
        Assert.True(r.IsOk && r.IsStale);
    }

    [Fact]
    public async Task NotFound_counts_as_breaker_success()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 4; i++) await _client.GetPlayerAsync("x");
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
    public async Task NotFound_is_negatively_cached_for_five_minutes()
    {
        _inner.KvkScores.Result = new(MightPulseStatus.NotFound, ErrorCode: "scores_unavailable");
        var a = await _client.GetKvkScoresAsync(7);
        _time.Advance(TimeSpan.FromMinutes(4));
        var b = await _client.GetKvkScoresAsync(7);
        Assert.Equal(MightPulseStatus.NotFound, a.Status);
        Assert.Equal(MightPulseStatus.NotFound, b.Status);
        Assert.Equal(1, _inner.KvkScores.Calls);

        _time.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        await _client.GetKvkScoresAsync(7);
        Assert.Equal(2, _inner.KvkScores.Calls);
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
        Assert.True((await _client.GetPlayerAsync("1")).IsOk);  // negative entry expired, now found
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await _client.GetPlayerAsync("1")).IsOk);  // served from the positive cache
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
    public async Task Ttls_per_data_kind()
    {
        _inner.Kingdom.Result = new(MightPulseStatus.Ok, new KingdomDetailDto());
        _inner.Kingdoms.Result = new(MightPulseStatus.Ok, new KingdomPage());
        _inner.KvkScores.Result = new(MightPulseStatus.Ok, new KvkScoresDto());
        _inner.Events.Result = new(MightPulseStatus.Ok, new KingdomEventsDto());
        await _client.GetKingdomAsync(1);
        await _client.GetKingdomsAsync();
        await _client.GetKvkScoresAsync(1);
        await _client.GetEventsAsync(1);

        _time.Advance(TimeSpan.FromMinutes(6));
        await _client.GetKingdomAsync(1);       // 30 min: cached
        await _client.GetKingdomsAsync();       // 6 h: cached
        await _client.GetKvkScoresAsync(1);     // 5 min: refetched
        await _client.GetEventsAsync(1);        // 1 h: cached
        Assert.Equal(1, _inner.Kingdom.Calls);
        Assert.Equal(1, _inner.Kingdoms.Calls);
        Assert.Equal(2, _inner.KvkScores.Calls);
        Assert.Equal(1, _inner.Events.Calls);

        _time.Advance(TimeSpan.FromMinutes(60));
        await _client.GetKingdomAsync(1);
        await _client.GetEventsAsync(1);
        await _client.GetKingdomsAsync();
        Assert.Equal(2, _inner.Kingdom.Calls);
        Assert.Equal(2, _inner.Events.Calls);
        Assert.Equal(1, _inner.Kingdoms.Calls);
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
        await _client.GetPlayerAsync("1");
        Assert.Equal(2, _inner.Player.Calls);
    }

    [Fact]
    public async Task Usage_bypasses_cached_only_governor_and_breaker()
    {
        _inner.Usage.Result = new(MightPulseStatus.Ok, new UsageDto());
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++) await _client.GetPlayerAsync("1");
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
        for (var i = 0; i < 10; i++) await _client.GetUsageAsync();
        Assert.False(Brk.IsOpen);
        Assert.Equal(10, _inner.Usage.Calls);

        // And success does not reset a failure streak.
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 4; i++) await _client.GetPlayerAsync("1");
        _inner.Usage.Result = new(MightPulseStatus.Ok, new UsageDto());
        await _client.GetUsageAsync();
        await _client.GetPlayerAsync("1");
        Assert.True(Brk.IsOpen);
    }

    [Fact]
    public async Task Cancelled_half_open_trial_is_aborted_and_next_call_goes_through()
    {
        _inner.Player.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 5; i++) await _client.GetPlayerAsync("1");
        _time.Advance(TimeSpan.FromMinutes(3));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        _inner.Player.Throws = new OperationCanceledException(cts.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _client.GetPlayerAsync("2", ct: cts.Token));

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

        var stale = await _client.GetPlayerAsync("1");
        Assert.True(stale.IsOk && stale.IsStale);

        var cold = await _client.GetPlayerAsync("2");
        Assert.Equal(MightPulseStatus.QuotaExhausted, cold.Status);
        Assert.Equal("no_key", cold.ErrorCode);
        Assert.Equal(1, _inner.Player.Calls);
    }

    [Fact]
    public async Task No_keys_at_all_is_QuotaExhausted_no_key()
    {
        var empty = new ApiKeyPool(new FakeApiKeyStore(), _time);
        var client = new ResilientMightPulseClient(_factory, empty, _cache, _settings, _time);
        var r = await client.GetPlayerAsync("1");
        Assert.Equal(MightPulseStatus.QuotaExhausted, r.Status);
        Assert.Equal("no_key", r.ErrorCode);
        Assert.Equal(0, _inner.Player.Calls);
    }

    [Fact]
    public async Task A_429_on_one_key_fails_over_to_the_next_key_in_the_same_call()
    {
        _store.Add(2);
        await _pool.ReloadAsync();
        _inner.Player.Enqueue(new(MightPulseStatus.QuotaExhausted, RetryAfter: TimeSpan.FromSeconds(30)));
        _inner.Player.Result = Ok();

        var r = await _client.GetPlayerAsync("1");

        Assert.True(r.IsOk);
        Assert.Equal(2, _inner.Player.Calls);
        Assert.Equal(2, _factory.Requests.Select(x => x.KeyId).Distinct().Count());
        Assert.All(_factory.Requests, x => Assert.False(x.ForceFresh));
    }

    [Fact]
    public async Task Usage_uses_the_first_key_without_lease_accounting()
    {
        _inner.Usage.Result = new(MightPulseStatus.Unavailable);
        for (var i = 0; i < 10; i++) await _client.GetUsageAsync();
        Assert.False(Assert.Single(_pool.Snapshot()).BreakerOpen);
        Assert.Equal(1, _factory.Requests.Select(x => x.KeyId).Distinct().Single());
    }

    [Fact]
    public async Task Usage_with_no_keys_is_QuotaExhausted_no_key()
    {
        var client = new ResilientMightPulseClient(_factory, new ApiKeyPool(new FakeApiKeyStore(), _time), _cache, _settings, _time);
        var r = await client.GetUsageAsync();
        Assert.Equal("no_key", r.ErrorCode);
    }

    // ---- DI wiring (R7d) ----

    private static ServiceProvider BuildProvider(FakeHttpHandler handler, FakeTimeProvider time)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<ISiteSettingsService>(new FakeSettings());
        services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1, "k"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MightPulse:ApiKey"] = "k",
        }).Build();
        services.AddMightPulse(config);
        services.AddHttpClient(MightPulseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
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
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
            public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
                TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = formatter(state, exception);
                if (state is IEnumerable<KeyValuePair<string, object?>> kvs)
                    text += " " + string.Join(" ", kvs.Select(kv => $"{kv.Key}={kv.Value}"));
                lock (p.Lines) p.Lines.Add(text);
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
        services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1, "SECRET-KEY-123"));
        services.AddMightPulse(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["MightPulse:BaseUrl"] = "https://api.example.test/v1" }).Build());
        services.AddHttpClient(MightPulseClientFactory.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var sp = services.BuildServiceProvider();

        await sp.GetRequiredService<IMightPulseClient>().GetUsageAsync();

        string[] lines;
        lock (provider.Lines) lines = provider.Lines.ToArray();
        Assert.Contains(lines, l => l.Contains("Authorization")); // the header is logged, but redacted
        Assert.DoesNotContain(lines, l => l.Contains("SECRET-KEY-123"));
    }
}
