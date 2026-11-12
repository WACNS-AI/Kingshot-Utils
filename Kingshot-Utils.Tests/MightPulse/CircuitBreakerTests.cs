using Kingshot_Utils.MightPulse;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class CircuitBreakerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));

    private static void Fail(CircuitBreaker b, int n) { for (var i = 0; i < n; i++) b.RecordFailure(); }

    [Fact]
    public void Breaker_opens_after_5_failures_and_half_opens_after_cooldown()
    {
        var b = new CircuitBreaker(_time);
        Fail(b, 4);
        Assert.False(b.IsOpen);
        b.RecordFailure();
        Assert.True(b.IsOpen);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(b.IsOpen);

        _time.Advance(TimeSpan.FromMinutes(1).Add(TimeSpan.FromSeconds(1)));
        Assert.False(b.IsOpen);           // half-open: one trial call
        Assert.True(b.IsOpen);            // trial in flight, others refused
        b.RecordSuccess();
        Assert.False(b.IsOpen);
    }

    [Fact]
    public void Half_open_failure_reopens()
    {
        var b = new CircuitBreaker(_time);
        Fail(b, 5);
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.False(b.IsOpen);
        b.RecordFailure();
        Assert.True(b.IsOpen);
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.False(b.IsOpen);
    }

    [Fact]
    public void Breaker_success_resets_failure_count()
    {
        var b = new CircuitBreaker(_time);
        Fail(b, 4);
        b.RecordSuccess();
        Fail(b, 4);
        Assert.False(b.IsOpen);
        b.RecordFailure();
        Assert.True(b.IsOpen);
    }

    [Fact]
    public void Custom_threshold_and_cooldown()
    {
        var b = new CircuitBreaker(_time, 2, TimeSpan.FromSeconds(10));
        Fail(b, 2);
        Assert.True(b.IsOpen);
        _time.Advance(TimeSpan.FromSeconds(11));
        Assert.False(b.IsOpen);
    }
}
