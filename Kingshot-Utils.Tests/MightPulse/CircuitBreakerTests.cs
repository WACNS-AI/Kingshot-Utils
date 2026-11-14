using Kingshot_Utils.MightPulse;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

public class CircuitBreakerTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));

    private static void Fail(CircuitBreaker b, int n)
    {
        for (var i = 0; i < n; i++)
            b.RecordFailure();
    }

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
        Assert.True(b.TryAcquire()); // half-open: one trial call
        Assert.True(b.IsOpen); // trial in flight
        Assert.False(b.TryAcquire()); // others refused
        b.RecordSuccess();
        Assert.False(b.IsOpen);
    }

    [Fact]
    public void Half_open_failure_reopens()
    {
        var b = new CircuitBreaker(_time);
        Fail(b, 5);
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(b.TryAcquire());
        b.RecordFailure();
        Assert.True(b.IsOpen);
        Assert.False(b.TryAcquire());
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(b.TryAcquire());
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
        Assert.True(b.TryAcquire());
    }

    [Fact]
    public void Reading_IsOpen_never_consumes_the_trial()
    {
        var b = new CircuitBreaker(_time);
        Fail(b, 5);
        _time.Advance(TimeSpan.FromMinutes(3));
        for (var i = 0; i < 5; i++)
            Assert.False(b.IsOpen);
        Assert.True(b.TryAcquire());
    }

    [Fact]
    public void TryAcquire_grants_exactly_one_trial_and_regrants_a_lost_one()
    {
        var b = new CircuitBreaker(_time);
        Assert.True(b.TryAcquire()); // closed
        Fail(b, 5);
        Assert.False(b.TryAcquire());
        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.True(b.TryAcquire());
        Assert.False(b.TryAcquire());
        Assert.False(b.TryAcquire());
        _time.Advance(TimeSpan.FromMinutes(3)); // trial never reported
        Assert.True(b.TryAcquire());
        b.RecordSuccess();
        Assert.True(b.TryAcquire());
        Assert.False(b.IsOpen);
    }

    [Fact]
    public void AbortTrial_is_noop_when_closed()
    {
        var b = new CircuitBreaker(new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero)));
        b.AbortTrial();
        Assert.False(b.IsOpen);
        Assert.True(b.TryAcquire());
    }

    [Fact]
    public void AbortTrial_makes_half_open_trial_immediately_regrantable_without_counting()
    {
        var t = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        var b = new CircuitBreaker(t);
        for (var i = 0; i < 5; i++)
        {
            b.TryAcquire();
            b.RecordFailure();
        }
        t.Advance(TimeSpan.FromMinutes(3));
        Assert.True(b.TryAcquire());
        Assert.False(b.TryAcquire()); // trial in flight
        b.AbortTrial();
        Assert.False(b.IsOpen);
        Assert.True(b.TryAcquire()); // re-granted at once
        b.RecordFailure(); // still half-open: failure re-opens
        Assert.True(b.IsOpen);
    }

    [Fact]
    public void AbortTrial_does_not_change_failure_count()
    {
        var b = new CircuitBreaker(new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero)));
        for (var i = 0; i < 4; i++)
            b.RecordFailure();
        b.AbortTrial();
        b.RecordFailure();
        Assert.True(b.IsOpen);
    }
}
