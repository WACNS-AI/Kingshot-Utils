using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The queue service: parallel sources, time limit, failure rows, snoozes, groups off and the cache. Uses the real database for snoozes and settings.</summary>
public class NeedsYouServiceTests
{
    private sealed class FakeSource(string group, Func<CancellationToken, Task<IReadOnlyList<NeedsYouItem>>> work) : INeedsYouSource
    {
        public int Calls;

        public string Group => group;

        public Task<IReadOnlyList<NeedsYouItem>> ListAsync(DateTime nowUtc, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return work(ct);
        }
    }

    private static NeedsYouItem Item(string key, string group, QueueSeverity sev, int count = 1, string href = "/admin/gift-codes") =>
        new(key, group, sev, "Queue.Codes.Pending", [count.ToString()], count, null, href, "Queue.Action.Open");

    private static FakeSource Fixed(string group, params NeedsYouItem[] items) => new(group, _ => Task.FromResult<IReadOnlyList<NeedsYouItem>>(items));

    private static (NeedsYouService Service, FakeTimeProvider Clock, SiteFactory Site) Build(params INeedsYouSource[] sources)
    {
        var site = new SiteFactory();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var service = new NeedsYouService(
            sources,
            new AdminQueueSnoozeStore(site.Services.GetRequiredService<IMySqlDb>(), clock),
            site.Services.GetRequiredService<ISettings>(),
            clock,
            NullLogger<NeedsYouService>.Instance
        );
        return (service, clock, site);
    }

    [Fact]
    public async Task Items_from_every_source_are_gathered_and_sorted()
    {
        var (service, _, site) = Build(
            Fixed("a", Item("a.warn", "a", QueueSeverity.Warn)),
            Fixed("b", Item("b.bad", "b", QueueSeverity.Bad), Item("b.info", "b", QueueSeverity.Info))
        );
        using var _s = site;
        var result = await service.GetAsync();
        Assert.Equal(["b.bad", "a.warn", "b.info"], result.Items.Select(i => i.Key));
        Assert.Empty(result.Failed);
        Assert.Equal(2, result.Attention);
    }

    [Fact]
    public async Task A_source_that_throws_becomes_a_failed_group_and_the_rest_still_show()
    {
        var (service, _, site) = Build(
            Fixed("ok", Item("ok.item", "ok", QueueSeverity.Warn)),
            new FakeSource("broken", _ => throw new InvalidOperationException("boom"))
        );
        using var _s = site;
        var result = await service.GetAsync();
        Assert.Equal(["ok.item"], result.Items.Select(i => i.Key));
        Assert.Equal(["broken"], result.Failed.Select(f => f.Group));
    }

    [Fact]
    public async Task A_source_that_is_too_slow_is_cut_off_at_the_time_limit()
    {
        var slow = new FakeSource("slow", async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None); // ignores its token on purpose
            return [];
        });
        var (service, _, site) = Build(slow, Fixed("ok", Item("ok.item", "ok", QueueSeverity.Warn)));
        using var _s = site;
        await site.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.source_timeout_ms", "200", null);

        var started = DateTime.UtcNow;
        var result = await service.GetAsync();

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Equal(["slow"], result.Failed.Select(f => f.Group));
        Assert.Equal(["ok.item"], result.Items.Select(i => i.Key));
    }

    [Fact]
    public async Task A_group_the_owner_switched_off_is_not_asked_and_not_shown()
    {
        var hidden = Fixed("noisy", Item("noisy.item", "noisy", QueueSeverity.Warn));
        var (service, _, site) = Build(hidden, Fixed("ok", Item("ok.item", "ok", QueueSeverity.Warn)));
        using var _s = site;
        await site.Services.GetRequiredService<ISettings>().SetAsync("admin.queue.groups_off", "[\"noisy\"]", null);

        var result = await service.GetAsync();

        Assert.Equal(["ok.item"], result.Items.Select(i => i.Key));
        Assert.Equal(0, hidden.Calls);
    }

    [Fact]
    public async Task A_snooze_hides_the_item_until_it_grows_or_the_time_passes()
    {
        var count = 3;
        var source = new FakeSource("codes", _ => Task.FromResult<IReadOnlyList<NeedsYouItem>>([Item("codes.pending", "codes", QueueSeverity.Warn, count)]));
        var (service, clock, site) = Build(source);
        using var _s = site;

        Assert.True(await service.SnoozeAsync("codes.pending", 24, "owner"));
        var hiddenNow = await service.GetAsync();
        Assert.Empty(hiddenNow.Items);
        Assert.Equal(["codes.pending"], hiddenNow.Snoozed.Select(i => i.Key));

        count = 4; // more codes wait now
        service.Invalidate();
        Assert.Equal(["codes.pending"], (await service.GetAsync()).Items.Select(i => i.Key));

        count = 3;
        service.Invalidate();
        Assert.Empty((await service.GetAsync()).Items);
        clock.Advance(TimeSpan.FromHours(25));
        service.Invalidate();
        Assert.Equal(["codes.pending"], (await service.GetAsync()).Items.Select(i => i.Key));
    }

    [Fact]
    public async Task Only_the_offered_hours_and_an_item_in_the_queue_can_be_snoozed()
    {
        var (service, _, site) = Build(Fixed("codes", Item("codes.pending", "codes", QueueSeverity.Warn)));
        using var _s = site;
        Assert.False(await service.SnoozeAsync("codes.pending", 5, "owner")); // 5 is not 24 or 168
        Assert.False(await service.SnoozeAsync("nothing.here", 24, "owner"));
        Assert.Single((await service.GetAsync()).Items);
        Assert.True(await service.SnoozeAsync("codes.pending", 168, "owner"));
    }

    [Fact]
    public async Task The_result_is_cached_until_it_is_dropped_and_a_failed_check_is_not_cached()
    {
        var source = Fixed("codes", Item("codes.pending", "codes", QueueSeverity.Warn));
        var broken = new FakeSource("broken", _ => throw new InvalidOperationException("boom"));
        var (cached, clock, site) = Build(source);
        using var _s = site;

        await cached.GetAsync();
        await cached.GetAsync();
        Assert.Equal(1, source.Calls);
        cached.Invalidate();
        await cached.GetAsync();
        Assert.Equal(2, source.Calls);
        clock.Advance(TimeSpan.FromSeconds(31)); // default cache is 30 s
        await cached.GetAsync();
        Assert.Equal(3, source.Calls);

        var (service, _, site2) = Build(broken);
        using var _s2 = site2;
        await service.GetAsync();
        await service.GetAsync();
        Assert.Equal(2, broken.Calls);
    }
}
