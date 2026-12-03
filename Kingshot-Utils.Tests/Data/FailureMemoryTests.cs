using Kingshot_Utils.Data;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Data;

public class FailureMemoryTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(5);

    [Fact]
    public void A_remembered_failure_is_rethrown_within_the_lifetime()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var memory = new FailureMemory(clock, Lifetime);
        memory.Remember(new InvalidOperationException("down"));

        clock.Advance(Lifetime - TimeSpan.FromMilliseconds(1));

        Assert.True(memory.IsRecent);
        var ex = Assert.Throws<InvalidOperationException>(() => memory.ThrowIfRecent());
        Assert.Equal("down", ex.Message);
    }

    [Fact]
    public void After_the_lifetime_nothing_is_rethrown()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var memory = new FailureMemory(clock, Lifetime);
        memory.Remember(new InvalidOperationException("down"));

        clock.Advance(Lifetime);

        Assert.False(memory.IsRecent);
        memory.ThrowIfRecent();
    }

    [Fact]
    public void Clear_forgets_the_failure()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var memory = new FailureMemory(clock, Lifetime);
        memory.Remember(new InvalidOperationException("down"));

        memory.Clear();

        Assert.False(memory.IsRecent);
        memory.ThrowIfRecent();
    }

    [Fact]
    public void Nothing_remembered_rethrows_nothing()
    {
        var memory = new FailureMemory(new FakeTimeProvider(DateTimeOffset.UtcNow), Lifetime);

        Assert.False(memory.IsRecent);
        memory.ThrowIfRecent();
    }

    [Fact]
    public void The_lifetime_counts_from_when_the_failure_was_remembered_not_from_an_earlier_time()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var memory = new FailureMemory(clock, Lifetime);

        // A read that hangs for 10 s before it fails: the memory starts when the failure is recorded.
        clock.Advance(TimeSpan.FromSeconds(10));
        memory.Remember(new InvalidOperationException("down"));

        clock.Advance(TimeSpan.FromSeconds(4)); // 14 s after the read began, 4 s after the failure
        Assert.Throws<InvalidOperationException>(() => memory.ThrowIfRecent());

        clock.Advance(TimeSpan.FromSeconds(1)); // 5 s after the failure
        memory.ThrowIfRecent();
    }
}
