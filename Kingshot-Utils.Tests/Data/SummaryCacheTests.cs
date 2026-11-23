using Kingshot_Utils.Data;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Data;

public class SummaryCacheTests
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(1);

    private static (SummaryCache Cache, FakeTimeProvider Clock) Make()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));
        return (new SummaryCache(clock), clock);
    }

    [Fact]
    public async Task Reuses_the_value_inside_the_ttl_and_runs_the_factory_again_after_it()
    {
        var (cache, clock) = Make();
        var calls = 0;

        Assert.Equal(1, await cache.GetOrAddAsync("a", Ttl, () => Task.FromResult(++calls)));
        Assert.Equal(1, await cache.GetOrAddAsync("a", Ttl, () => Task.FromResult(++calls)));
        Assert.Equal(1, calls);

        clock.Advance(Ttl + TimeSpan.FromSeconds(1));
        Assert.Equal(2, await cache.GetOrAddAsync("a", Ttl, () => Task.FromResult(++calls)));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Zero_ttl_calls_the_factory_every_time_and_stores_nothing()
    {
        var (cache, _) = Make();
        var calls = 0;

        Assert.Equal(1, await cache.GetOrAddAsync("a", TimeSpan.Zero, () => Task.FromResult(++calls)));
        Assert.Equal(2, await cache.GetOrAddAsync("a", TimeSpan.Zero, () => Task.FromResult(++calls)));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task A_throwing_factory_is_not_cached()
    {
        var (cache, _) = Make();
        var calls = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.GetOrAddAsync<int>(
                "a",
                Ttl,
                () =>
                {
                    calls++;
                    throw new InvalidOperationException("boom");
                }
            )
        );

        Assert.Equal(7, await cache.GetOrAddAsync("a", Ttl, () => { calls++; return Task.FromResult(7); }));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Different_keys_do_not_share_a_value()
    {
        var (cache, _) = Make();

        Assert.Equal("one", await cache.GetOrAddAsync("a", Ttl, () => Task.FromResult("one")));
        Assert.Equal("two", await cache.GetOrAddAsync("b", Ttl, () => Task.FromResult("two")));
    }

    [Fact]
    public async Task Keeps_at_most_MaxEntries_and_drops_the_oldest_first()
    {
        var (cache, _) = Make();
        var calls = new Dictionary<string, int>();

        async Task<int> Get(string key)
        {
            return await cache.GetOrAddAsync(
                key,
                Ttl,
                () =>
                {
                    calls[key] = calls.GetValueOrDefault(key) + 1;
                    return Task.FromResult(calls[key]);
                }
            );
        }

        for (var i = 0; i <= SummaryCache.MaxEntries; i++)
            await Get($"k{i}");

        // The newest key is still cached; the oldest was dropped to make room.
        await Get($"k{SummaryCache.MaxEntries}");
        Assert.Equal(1, calls[$"k{SummaryCache.MaxEntries}"]);

        await Get("k0");
        Assert.Equal(2, calls["k0"]);
    }

    [Fact]
    public async Task Concurrent_callers_share_one_factory_call()
    {
        var (cache, _) = Make();
        var calls = 0;

        async Task<int> Slow()
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(10);
            return 7;
        }

        var results = await Task.WhenAll(cache.GetOrAddAsync("a", Ttl, Slow), cache.GetOrAddAsync("a", Ttl, Slow));

        Assert.Equal([7, 7], results);
        Assert.Equal(1, calls);
    }
}
