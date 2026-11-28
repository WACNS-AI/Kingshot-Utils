using Kingshot_Utils.MightPulse;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class QuotaGovernorTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));

    private QuotaGovernor Gov() => new(_time);

    [Fact]
    public void No_snapshot_allows_everything()
    {
        var g = Gov();
        Assert.Null(g.Latest);
        Assert.True(g.CanSpend(CallPriority.Background, 3000));
        Assert.True(g.CanSpend(CallPriority.Interactive, 3000));
    }

    [Fact]
    public void Observe_stores_latest()
    {
        var g = Gov();
        var s = new RateLimitSnapshot(120, 100, null, 10000, 9000, null);
        g.Observe(s);
        Assert.Equal(s, g.Latest);
    }

    [Fact]
    public void Background_is_refused_inside_interactive_reserve()
    {
        var g = Gov();
        g.Observe(new(null, 100, null, 10000, 2999, null));
        Assert.False(g.CanSpend(CallPriority.Background, 3000));
        Assert.True(g.CanSpend(CallPriority.Interactive, 3000));
    }

    [Fact]
    public void Background_is_refused_at_exactly_the_reserve()
    {
        var g = Gov();
        g.Observe(new(null, 100, null, 10000, 3000, null));
        Assert.False(g.CanSpend(CallPriority.Background, 3000));
        g.Observe(new(null, 100, null, 10000, 3001, null));
        Assert.True(g.CanSpend(CallPriority.Background, 3000));
    }

    [Fact]
    public void Day_exhausted_refuses_everything_until_reset()
    {
        var g = Gov();
        g.Observe(new(null, 100, null, 10000, 0, _time.GetUtcNow().AddHours(2)));
        Assert.False(g.CanSpend(CallPriority.Interactive, 0));
        Assert.False(g.CanSpend(CallPriority.Background, 0));
        _time.Advance(TimeSpan.FromHours(2).Add(TimeSpan.FromSeconds(1)));
        Assert.True(g.CanSpend(CallPriority.Interactive, 0));
    }

    [Fact]
    public void Minute_exhausted_refuses_until_reset()
    {
        var g = Gov();
        g.Observe(new(120, 0, _time.GetUtcNow().AddSeconds(20), 10000, 9000, null));
        Assert.False(g.CanSpend(CallPriority.Interactive, 3000));
        _time.Advance(TimeSpan.FromSeconds(21));
        Assert.True(g.CanSpend(CallPriority.Interactive, 3000));
    }

    [Fact]
    public void Minute_exhausted_without_reset_recovers_after_one_minute()
    {
        var g = Gov();
        g.Observe(new(120, 0, null, 10000, 9000, null));
        _time.Advance(TimeSpan.FromSeconds(59));
        Assert.False(g.CanSpend(CallPriority.Interactive, 0));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(g.CanSpend(CallPriority.Interactive, 0));
    }

    [Fact]
    public void Block_honours_retry_after()
    {
        var g = Gov();
        g.Block(TimeSpan.FromSeconds(30));
        Assert.False(g.CanSpend(CallPriority.Interactive, 0));
        _time.Advance(TimeSpan.FromSeconds(31));
        Assert.True(g.CanSpend(CallPriority.Interactive, 0));
    }

    [Fact]
    public void Block_never_shortens_an_existing_block()
    {
        var g = Gov();
        g.Block(TimeSpan.FromSeconds(60));
        g.Block(TimeSpan.FromSeconds(5));
        _time.Advance(TimeSpan.FromSeconds(30));
        Assert.False(g.CanSpend(CallPriority.Interactive, 0));
    }

    [Fact]
    public void Reserves_only_the_configured_share_of_minute_slots()
    {
        var g = Gov();
        g.Observe(new(60, 60, _time.GetUtcNow().AddMinutes(1), 5000, 5000, null));
        for (var i = 0; i < 30; i++)
        {
            var reservation = g.TryReserve(CallPriority.Background, 4, 50);
            Assert.NotNull(reservation);
            g.Complete(reservation.Value);
        }
        Assert.Null(g.TryReserve(CallPriority.Background, 4, 50));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 4, 50));
    }

    [Fact]
    public void Concurrent_slots_release_on_completion_and_abort()
    {
        var g = Gov();
        var first = g.TryReserve(CallPriority.Background, 1, 100);
        Assert.NotNull(first);
        Assert.Null(g.TryReserve(CallPriority.Background, 1, 100));
        g.Complete(first.Value);
        Assert.NotNull(g.TryReserve(CallPriority.Background, 1, 100));
    }

    [Fact]
    public void Confirmed_free_call_returns_its_minute_slot()
    {
        var g = Gov();
        g.Observe(new(1, 1, _time.GetUtcNow().AddMinutes(1), 5000, 5000, null));
        var first = g.TryReserve(CallPriority.Background, 1, 100);
        Assert.NotNull(first);
        g.Complete(first.Value, freeCall: true);
        Assert.NotNull(g.TryReserve(CallPriority.Background, 1, 100));
    }
}
