using Kingshot_Utils.Crawler;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Admin;

public class SummaryCachingTests
{
    private sealed class UnusedRefresher : IMightPulseRefresher
    {
        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct) =>
            throw new NotSupportedException("The crawler stats never refresh data.");
    }

    private static async Task SetCacheSeconds(ISiteSettingsService settings, int seconds) =>
        await settings.SaveAsync((await settings.GetAsync()) with { SummaryCacheSeconds = seconds });

    private static async Task InsertQueued(IMySqlDb db, string prefix, int count)
    {
        for (var i = 0; i < count; i++)
            await db.ExecuteAsync(
                "INSERT IGNORE INTO crawl_queue (resource_key, kind, due_utc, discovered_utc) VALUES (@k, 'player', @now, @now)",
                new { k = $"player:{prefix}:{i}", now = DateTime.UtcNow }
            );
    }

    [Fact]
    public async Task Crawler_kind_counts_are_cached_for_the_configured_seconds()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SetCacheSeconds(settings, 60);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var job = new CrawlerJob(
            new UnusedRefresher(),
            f.Services.GetRequiredService<StoredResourceStore>(),
            settings,
            db,
            clock,
            new SummaryCache(clock)
        );

        await InsertQueued(db, "a", 3);
        Assert.Equal(3, (await job.StatsAsync()).Kinds.Single(k => k.Kind == "player").Total);

        await InsertQueued(db, "b", 2);
        Assert.Equal(3, (await job.StatsAsync()).Kinds.Single(k => k.Kind == "player").Total);

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(5, (await job.StatsAsync()).Kinds.Single(k => k.Kind == "player").Total);
    }

    [Fact]
    public async Task Crawler_kind_counts_are_fresh_when_the_cache_is_off()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SetCacheSeconds(settings, 0);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var job = new CrawlerJob(
            new UnusedRefresher(),
            f.Services.GetRequiredService<StoredResourceStore>(),
            settings,
            db,
            TimeProvider.System,
            new SummaryCache(TimeProvider.System)
        );

        await InsertQueued(db, "a", 3);
        Assert.Equal(3, (await job.StatsAsync()).Kinds.Single(k => k.Kind == "player").Total);

        await InsertQueued(db, "b", 2);
        Assert.Equal(5, (await job.StatsAsync()).Kinds.Single(k => k.Kind == "player").Total);
    }

    [Fact]
    public async Task Usage_summary_is_served_from_cache_for_the_same_minute_window()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SetCacheSeconds(settings, 60);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var db = new CountingDb(f.Services.GetRequiredService<IMySqlDb>());
        var log = new ApiCallLog(db, settings, clock, new SummaryCache(clock));
        var t = new DateTime(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

        await log.SummaryAsync(t, t.AddHours(1));
        var first = db.Queries;
        Assert.True(first > 0);

        // Seconds inside the same minutes round to the same key, so the repeat view runs no queries.
        await log.SummaryAsync(t.AddSeconds(20), t.AddHours(1).AddSeconds(40));
        Assert.Equal(first, db.Queries);

        // A different window is a different key and runs again.
        await log.SummaryAsync(t.AddMinutes(5), t.AddHours(1));
        Assert.Equal(first * 2, db.Queries);
    }

    [Fact]
    public async Task Usage_summary_is_fresh_when_the_cache_is_off()
    {
        using var f = new SiteFactory();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await SetCacheSeconds(settings, 0);
        var db = new CountingDb(f.Services.GetRequiredService<IMySqlDb>());
        var log = new ApiCallLog(db, settings, TimeProvider.System, new SummaryCache(TimeProvider.System));
        var t = new DateTime(2026, 11, 23, 10, 0, 0, DateTimeKind.Utc);

        await log.SummaryAsync(t, t.AddHours(1));
        var first = db.Queries;
        await log.SummaryAsync(t, t.AddHours(1));
        Assert.Equal(first * 2, db.Queries);
    }
}
