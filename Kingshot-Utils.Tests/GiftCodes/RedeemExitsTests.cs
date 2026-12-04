using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemExitsTests
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1);
    // Only how long a test waits for an answer before failing instead of hanging; the cool-down tests use Short as a duration.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly RedeemAnswer Limited = new(RedeemOutcome.RateLimited, "x");
    private static readonly RedeemAnswer Fine = new(RedeemOutcome.Success, "ok");

    private static (RedeemExits Exits, SiteSettings S, FakeTimeProvider Clock) Make(
        int proxies = 0,
        bool direct = true,
        Func<SiteSettings, SiteSettings>? tune = null
    )
    {
        var protector = new SecretProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero));
        var s = new SiteSettings { GiftRedeemUseDirect = direct };
        if (proxies > 0)
            s = s with
            {
                GiftRedeemProxiesProtected = protector.Protect(
                    SecretPurposes.GiftRedeemProxies,
                    string.Join('\n', Enumerable.Range(0, proxies).Select(i => $"socks5://203.0.113.{10 + i}:1080"))
                ),
            };
        if (tune is not null)
            s = tune(s);
        return (new RedeemExits(protector, new NoWaitPacer(), clock), s, clock);
    }

    /// <summary>A disposed client fails at once with ObjectDisposedException; a live one fails only on the cancelled token.</summary>
    private static async Task<Exception?> SendCancelledAsync(HttpMessageInvoker client)
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        return await Record.ExceptionAsync(() =>
            client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "http://203.0.113.1/"), cts.Token)
        );
    }

    [Fact]
    public async Task Retired_exits_are_disposed_after_five_minutes()
    {
        var (exits, s, clock) = Make(proxies: 1, direct: false);
        var retired = exits.All(s).Single().Client!;

        // The owner turns the direct connection on: the proxy exit is rebuilt and retired.
        exits.All(s with { GiftRedeemUseDirect = true });
        clock.Advance(TimeSpan.FromMinutes(4));
        exits.All(s with { GiftRedeemUseDirect = false }); // a rebuild before five minutes: still in use
        Assert.IsNotType<ObjectDisposedException>(await SendCancelledAsync(retired));

        clock.Advance(TimeSpan.FromMinutes(1));
        exits.All(s with { GiftRedeemUseDirect = true }); // a rebuild after five minutes disposes it
        Assert.IsType<ObjectDisposedException>(await SendCancelledAsync(retired));
    }

    [Fact]
    public async Task A_busy_exit_is_not_handed_out_again_until_released()
    {
        var (exits, s, _) = Make();
        var a = await exits.NextAsync(s, CancellationToken.None);
        var second = exits.NextAsync(s, CancellationToken.None);
        Assert.False(second.IsCompleted);
        exits.Release(a!);
        Assert.Same(a, await second.WaitAsync(Patience));
    }

    [Fact]
    public async Task All_cooling_returns_null_at_once_even_with_others_busy()
    {
        var (exits, s, _) = Make();
        var a = await exits.NextAsync(s, CancellationToken.None);
        exits.CoolDown(a!, s);
        exits.Release(a!);
        Assert.Null(await exits.NextAsync(s, CancellationToken.None).WaitAsync(Patience));
    }

    [Fact]
    public async Task A_waiter_returns_null_when_the_busy_exit_ends_up_cooling()
    {
        var (exits, s, _) = Make();
        var a = await exits.NextAsync(s, CancellationToken.None);
        var second = exits.NextAsync(s, CancellationToken.None);
        Assert.False(second.IsCompleted);
        exits.CoolDown(a!, s);
        exits.Release(a!);
        Assert.Null(await second.WaitAsync(Patience));
    }

    [Fact]
    public async Task Cancelling_a_wait_for_a_free_exit_throws_OperationCanceled_and_the_holder_keeps_its_exit()
    {
        var (exits, s, _) = Make();
        var a = await exits.NextAsync(s, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var second = exits.NextAsync(s, cts.Token);
        Assert.False(second.IsCompleted);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(Patience));

        var third = exits.NextAsync(s, CancellationToken.None);
        Assert.False(third.IsCompleted); // still held
        exits.Release(a!);
        Assert.Same(a, await third.WaitAsync(Patience));
    }

    [Fact]
    public async Task A_pacer_failure_releases_the_exit()
    {
        var protector = new SecretProtector(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        var pacer = new ThrowingPacer();
        var exits = new RedeemExits(protector, pacer, TimeProvider.System);
        var s = new SiteSettings();
        await Assert.ThrowsAsync<OperationCanceledException>(() => exits.NextAsync(s, CancellationToken.None));
        pacer.Throw = false;
        Assert.NotNull(await exits.NextAsync(s, CancellationToken.None).WaitAsync(Patience));
    }

    [Fact]
    public async Task Untried_proxies_come_before_a_proxy_that_just_failed()
    {
        var (exits, s, clock) = Make(3, direct: false);
        var p0 = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.Record(p0, Limited, TimeSpan.FromSeconds(1));
        exits.CoolDown(p0, s);
        exits.Release(p0);
        clock.Advance(TimeSpan.FromMinutes(11));

        var first = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.Release(first);
        var second = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.Release(second);
        Assert.NotSame(p0, first);
        Assert.NotSame(p0, second);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task Healthy_answer_resets_consecutive_problems()
    {
        var (exits, s, _) = Make();
        var a = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.Record(a, Limited, Short);
        exits.Record(a, new RedeemAnswer(RedeemOutcome.Failed, "p", ExitProblem: true), Short);
        Assert.Equal(2, exits.Status(s).Single().ConsecutiveProblems);
        exits.Record(a, Fine, Short);
        Assert.Equal(0, exits.Status(s).Single().ConsecutiveProblems);
    }

    [Fact]
    public async Task Rest_doubles_up_to_the_cap()
    {
        var (exits, s, clock) = Make(tune: x => x with { GiftRedeemRetryDelayMinutes = 10, GiftRedeemProxyMaxRestMinutes = 60 });
        var a = (await exits.NextAsync(s, CancellationToken.None))!;
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var expected in new[] { 10, 20, 40, 60 })
        {
            exits.Record(a, Limited, Short);
            exits.CoolDown(a, s);
            Assert.Equal(now.AddMinutes(expected), exits.Status(s).Single().CoolingUntilUtc);
        }

        var capped = s with { GiftRedeemProxyMaxRestMinutes = 15 };
        exits.ClearCoolDowns();
        exits.Record(a, Limited, Short);
        exits.CoolDown(a, capped);
        Assert.Equal(now.AddMinutes(10), exits.Status(s).Single().CoolingUntilUtc);
        exits.Record(a, Limited, Short);
        exits.CoolDown(a, capped);
        Assert.Equal(now.AddMinutes(15), exits.Status(s).Single().CoolingUntilUtc);
    }

    [Fact]
    public async Task The_cap_wins_even_when_below_the_base()
    {
        var (exits, s, clock) = Make(tune: x => x with { GiftRedeemRetryDelayMinutes = 30, GiftRedeemProxyMaxRestMinutes = 5 });
        var a = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.CoolDown(a, s);
        Assert.Equal(clock.GetUtcNow().UtcDateTime.AddMinutes(5), exits.Status(s).Single().CoolingUntilUtc);
    }

    [Fact]
    public async Task Rest_does_not_overflow_with_many_problems()
    {
        var (exits, s, clock) = Make(tune: x => x with { GiftRedeemRetryDelayMinutes = 1440, GiftRedeemProxyMaxRestMinutes = 1440 });
        var a = (await exits.NextAsync(s, CancellationToken.None))!;
        for (var i = 0; i < 100; i++)
            exits.Record(a, new RedeemAnswer(RedeemOutcome.Failed, "p", ExitProblem: true), Short);
        exits.CoolDown(a, s);
        Assert.Equal(clock.GetUtcNow().UtcDateTime.AddMinutes(1440), exits.Status(s).Single().CoolingUntilUtc);
    }

    [Fact]
    public async Task ReadyCount_and_AverageCallSeconds()
    {
        var (exits, s, _) = Make(2);
        Assert.Null(exits.AverageCallSeconds());
        Assert.Equal(3, exits.ReadyCount(s));
        var a = (await exits.NextAsync(s, CancellationToken.None))!;
        exits.Record(a, Fine, TimeSpan.FromSeconds(2));
        exits.Record(a, Fine, TimeSpan.FromSeconds(4));
        Assert.Equal(2.4, exits.AverageCallSeconds()!.Value, 6);
        Assert.Equal(3, exits.ReadyCount(s)); // busy counts as ready
        exits.CoolDown(a, s);
        Assert.Equal(2, exits.ReadyCount(s));
    }

    [Fact]
    public async Task Round_robin_among_equals()
    {
        var (exits, s, _) = Make(3, direct: false);
        var order = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var e = (await exits.NextAsync(s, CancellationToken.None))!;
            order.Add(e.Label);
            exits.Release(e);
        }

        Assert.Equal(["socks5://203.0.113.10:1080", "socks5://203.0.113.11:1080", "socks5://203.0.113.12:1080"], order);
    }

    private sealed class ThrowingPacer : IRedeemPacer
    {
        public bool Throw { get; set; } = true;

        public Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct) =>
            Throw ? throw new OperationCanceledException() : Task.CompletedTask;
    }
}
