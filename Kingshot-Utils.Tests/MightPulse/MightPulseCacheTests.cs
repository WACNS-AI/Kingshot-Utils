using Kingshot_Utils.MightPulse;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class MightPulseCacheTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));

    private static MightPulseResult<string> R(string v) => new(MightPulseStatus.Ok, v);

    [Fact]
    public void Set_sweeps_entries_past_stale_retention_without_them_being_read()
    {
        var cache = new MightPulseCache(_time);
        cache.Set("a", R("a"));
        cache.Set("b", R("b"));
        _time.Advance(MightPulseCache.StaleRetention + TimeSpan.FromMinutes(1));
        cache.Set("c", R("c"));
        Assert.Equal(1, cache.Count);
        Assert.NotNull(cache.Get<string>("c"));
    }

    [Fact]
    public void Sweep_runs_at_most_once_every_ten_minutes()
    {
        var cache = new MightPulseCache(_time);
        cache.Set("a", R("a"));
        _time.Advance(MightPulseCache.StaleRetention - TimeSpan.FromMinutes(5));
        cache.Set("b", R("b"));                 // sweeps; "a" is still within retention
        Assert.Equal(2, cache.Count);

        _time.Advance(TimeSpan.FromMinutes(6)); // "a" is now past retention, but the last sweep was 6 min ago
        cache.Set("c", R("c"));
        Assert.Equal(3, cache.Count);

        _time.Advance(TimeSpan.FromMinutes(4)); // 10 min since the last sweep
        cache.Set("d", R("d"));
        Assert.Equal(3, cache.Count);
        Assert.Null(cache.Get<string>("a"));
    }

    [Fact]
    public void Entry_count_is_capped_by_evicting_the_oldest()
    {
        var cache = new MightPulseCache(_time, maxEntries: 10);
        for (var i = 0; i < 25; i++)
        {
            cache.Set($"k{i}", R(i.ToString()));
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.True(cache.Count <= 10, $"count {cache.Count} after {i + 1} sets");
        }

        Assert.Null(cache.Get<string>("k0"));
        Assert.Null(cache.Get<string>("k14"));
        Assert.NotNull(cache.Get<string>("k24"));
        Assert.NotNull(cache.Get<string>("k23"));
    }

    [Fact]
    public void Default_cap_is_twenty_thousand()
    {
        Assert.Equal(20_000, MightPulseCache.DefaultMaxEntries);
    }
}
