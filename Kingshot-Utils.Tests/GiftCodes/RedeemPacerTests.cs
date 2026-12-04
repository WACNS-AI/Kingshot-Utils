using Kingshot_Utils.Features.GiftCodes.Redeem;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemPacerTests
{
    private const int PerMinute = 30; // 2 s between calls on one exit

    private static (FakeTimeProvider Clock, RedeemPacer Pacer) NewPacer()
    {
        var clock = new FakeTimeProvider(RedeemEnv.T0);
        return (clock, new RedeemPacer(clock));
    }

    /// <summary>Gives the continuation of a completed timer a chance to run before a completion check.</summary>
    private static async Task SettleAsync() => await Task.Delay(50);

    [Fact]
    public async Task Different_exits_do_not_wait_for_each_other()
    {
        var (clock, pacer) = NewPacer();

        await pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        var secondA = pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        await SettleAsync();
        Assert.False(secondA.IsCompleted);

        var b = pacer.WaitTurnAsync("b", PerMinute, CancellationToken.None);
        await b.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(RedeemEnv.T0, clock.GetUtcNow());
        Assert.False(secondA.IsCompleted);
    }

    [Fact]
    public async Task Same_exit_is_spaced_by_60_over_per_minute()
    {
        var (clock, pacer) = NewPacer();

        await pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        var second = pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);

        clock.Advance(TimeSpan.FromSeconds(1.9));
        await SettleAsync();
        Assert.False(second.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(0.1));
        await second.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Three_callers_on_one_exit_get_consecutive_slots()
    {
        var (clock, pacer) = NewPacer();

        var first = pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        var second = pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        var third = pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        await first.WaitAsync(TimeSpan.FromSeconds(30));

        clock.Advance(TimeSpan.FromSeconds(2));
        await second.WaitAsync(TimeSpan.FromSeconds(30));
        await SettleAsync();
        Assert.False(third.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(2));
        await third.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Cancelling_a_waiter_does_not_block_others()
    {
        var (clock, pacer) = NewPacer();

        await pacer.WaitTurnAsync("a", PerMinute, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var cancelled = pacer.WaitTurnAsync("a", PerMinute, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.True(cancelled.IsCanceled);

        var b = pacer.WaitTurnAsync("b", PerMinute, CancellationToken.None);
        await b.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(RedeemEnv.T0, clock.GetUtcNow());
    }
}
