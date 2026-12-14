using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class DataSourceStatusServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeApiKeyStore _store = new();

    private sealed class MemorySettings(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ThrowingSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => throw new InvalidOperationException("down");

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => throw new InvalidOperationException("down");
    }

    private (DataSourceStatusService Service, ApiKeyPool Pool) Build(ISiteSettingsService settings)
    {
        var pool = new ApiKeyPool(_store, _time);
        
        return (new DataSourceStatusService(settings, pool, _time, NullLogger<DataSourceStatusService>.Instance), pool);
    }

    [Fact]
    public async Task With_a_key_that_has_room_it_is_live()
    {
        _store.Add(1);
        var (svc, _) = Build(new MemorySettings(new SiteSettings()));
        var status = await svc.GetAsync();
        Assert.Null(status.Reason);
        Assert.Null(status.ResumesAt);
    }

    [Fact]
    public async Task An_unloaded_pool_is_loaded_first_so_there_is_no_false_limit()
    {
        _store.Add(1);
        var (svc, pool) = Build(new MemorySettings(new SiteSettings()));
        Assert.Empty(pool.Snapshot());
        Assert.Null((await svc.GetAsync()).Reason);
        Assert.Single(pool.Snapshot());
    }

    [Fact]
    public async Task Cached_only_mode_is_paused()
    {
        _store.Add(1);
        var (svc, _) = Build(new MemorySettings(new SiteSettings { CachedOnlyMode = true }));
        var status = await svc.GetAsync();
        Assert.Equal(SavedCopyPolicy.Paused, status.Reason);
        Assert.Null(status.ResumesAt);
    }

    [Fact]
    public async Task A_used_up_day_is_limit_and_resumes_at_the_earliest_reset()
    {
        _store.Add(1, accountGroup: "a").Add(2, accountGroup: "b");
        var (svc, pool) = Build(new MemorySettings(new SiteSettings()));
        await pool.ReloadAsync();
        var early = _time.GetUtcNow().AddHours(3);
        var late = _time.GetUtcNow().AddHours(9);
        pool.LeaseOf(1)!.Governor.Observe(new RateLimitSnapshot(null, null, null, 10000, 0, late));
        pool.LeaseOf(2)!.Governor.Observe(new RateLimitSnapshot(null, null, null, 10000, 0, early));
        var status = await svc.GetAsync();
        Assert.Equal(SavedCopyPolicy.Limit, status.Reason);
        Assert.Equal(early, status.ResumesAt);
    }

    [Fact]
    public async Task Every_breaker_open_is_busy()
    {
        _store.Add(1);
        var (svc, pool) = Build(new MemorySettings(new SiteSettings()));
        await pool.ReloadAsync();
        for (var i = 0; i < 20; i++)
            pool.Report(pool.LeaseOf(1)!, MightPulseStatus.Unavailable, null);
        Assert.True(pool.Snapshot().All(h => h.BreakerOpen));
        var status = await svc.GetAsync();
        Assert.Equal(SavedCopyPolicy.Busy, status.Reason);
        Assert.Null(status.ResumesAt);
    }

    [Fact]
    public async Task A_settings_store_that_throws_counts_as_live_and_does_not_throw()
    {
        var (svc, _) = Build(new ThrowingSettings());
        var status = await svc.GetAsync();
        Assert.Null(status.Reason);
    }
}
