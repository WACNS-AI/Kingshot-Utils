using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The owner-login throttle keeps its count in the database, so it holds across every node of the site.</summary>
public class LoginThrottleTests : IClassFixture<SiteFactory>
{
    private readonly IMySqlDb _db;

    public LoginThrottleTests(SiteFactory site) => _db = site.Services.GetRequiredService<IMySqlDb>();

    private static string Ip() => "10." + Random.Shared.Next(0, 255) + "." + Random.Shared.Next(0, 255) + "." + Random.Shared.Next(1, 255);

    [Fact]
    public async Task Throttle_locks_for_five_minutes_after_five_failures_then_releases()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var t = new LoginThrottle(_db, clock);
        var ip = Ip();

        for (var i = 0; i < 4; i++)
            await t.RecordFailureAsync(ip, default);

        Assert.False(await t.IsLockedOutAsync(ip, default));
        await t.RecordFailureAsync(ip, default);
        Assert.True(await t.IsLockedOutAsync(ip, default));
        Assert.False(await t.IsLockedOutAsync(Ip(), default));

        clock.Advance(TimeSpan.FromMinutes(4.9));
        Assert.True(await t.IsLockedOutAsync(ip, default));
        clock.Advance(TimeSpan.FromMinutes(0.2));
        Assert.False(await t.IsLockedOutAsync(ip, default));

        // The count starts over once the lock lapses.
        await t.RecordFailureAsync(ip, default);
        Assert.False(await t.IsLockedOutAsync(ip, default));
    }

    [Fact]
    public async Task Throttle_reset_clears_failures()
    {
        var t = new LoginThrottle(_db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var ip = Ip();
        for (var i = 0; i < 4; i++)
            await t.RecordFailureAsync(ip, default);

        await t.ResetAsync(ip, default);
        await t.RecordFailureAsync(ip, default);

        Assert.False(await t.IsLockedOutAsync(ip, default));
    }

    [Fact]
    public async Task Failures_count_across_nodes()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var nodeA = new LoginThrottle(_db, clock);
        var nodeB = new LoginThrottle(_db, clock);
        var ip = Ip();

        for (var i = 0; i < 3; i++)
            await nodeA.RecordFailureAsync(ip, default);
        for (var i = 0; i < 2; i++)
            await nodeB.RecordFailureAsync(ip, default);

        Assert.True(await nodeA.IsLockedOutAsync(ip, default));
        Assert.True(await nodeB.IsLockedOutAsync(ip, default));
    }

    [Fact]
    public async Task A_database_error_never_locks_everyone_out()
    {
        var t = new LoginThrottle(new FailingDb(), new FakeTimeProvider(DateTimeOffset.UtcNow));

        await t.RecordFailureAsync("1.2.3.4", default); // must not throw

        Assert.False(await t.IsLockedOutAsync("1.2.3.4", default));
    }
}
