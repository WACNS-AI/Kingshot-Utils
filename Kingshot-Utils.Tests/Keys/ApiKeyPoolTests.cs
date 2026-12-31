using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Keys;

public class ApiKeyPoolTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeApiKeyStore _store = new();

    private ApiKeyPool Pool() => new(_store, _time);

    private static RateLimitSnapshot Day(int remaining) => new(null, null, null, 10000, remaining, null);

    private static async Task<ApiKeyLease> Lease(ApiKeyPool pool, string resource = "r") =>
        (await pool.AcquireAsync(resource, CallPriority.Interactive, 0, default))!;

    [Fact]
    public async Task No_keys_returns_null()
    {
        var pool = Pool();
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
        Assert.False(pool.AnyAvailable(CallPriority.Interactive, 0));
        Assert.Empty(pool.Snapshot());
    }

    [Fact]
    public async Task Every_key_observes_the_same_account_quota()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(100));
        pool.LeaseOf(2)!.Governor.Observe(Day(900));

        Assert.Same(pool.LeaseOf(1)!.Governor, pool.LeaseOf(2)!.Governor);
        Assert.Equal(900, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
    }

    [Fact]
    public async Task Adding_a_key_does_not_reset_the_account_quota()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(0));
        _store.Add(3);
        await pool.ReloadAsync();
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
        Assert.Equal(0, pool.LeaseOf(3)!.Governor.Latest!.RemainingDay);
    }

    [Fact]
    public async Task Keys_from_different_accounts_have_independent_quota()
    {
        _store.Add(1, accountGroup: "account-a").Add(2, accountGroup: "account-b");
        using var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(0));
        pool.LeaseOf(2)!.Governor.Observe(Day(100));

        Assert.NotSame(pool.LeaseOf(1)!.Governor, pool.LeaseOf(2)!.Governor);
        Assert.Equal(2, (await Lease(pool)).KeyId);
        Assert.Equal(0, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
    }

    [Fact]
    public async Task Same_resource_within_10_minutes_sticks_to_same_key()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(500));
        pool.LeaseOf(2)!.Governor.Observe(Day(900));
        Assert.Equal(1, (await Lease(pool, "player|1")).KeyId);

        pool.LeaseOf(1)!.Governor.Observe(Day(5000));
        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(1, (await Lease(pool, "player|1")).KeyId);
    }

    [Fact]
    public async Task Sticky_expires_after_10_minutes_without_changing_account_quota()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(500));
        pool.LeaseOf(2)!.Governor.Observe(Day(900));
        Assert.Equal(1, (await Lease(pool, "player|1")).KeyId);

        pool.LeaseOf(1)!.Governor.Observe(Day(5000));
        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        Assert.Equal(1, (await Lease(pool, "player|1")).KeyId);
    }

    [Fact]
    public async Task QuotaExhausted_blocks_every_key_until_retry_after()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(900));
        pool.LeaseOf(2)!.Governor.Observe(Day(100));

        var first = await Lease(pool, "a");
        Assert.Equal(1, first.KeyId);
        pool.Report(first, MightPulseStatus.QuotaExhausted, TimeSpan.FromSeconds(30));

        Assert.Null(await pool.AcquireAsync("a", CallPriority.Interactive, 0, default));
        Assert.NotNull(Assert.Single(pool.Snapshot(), h => h.KeyId == 1).BlockedUntil);

        _time.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(1, (await Lease(pool, "b")).KeyId);
        Assert.Null(Assert.Single(pool.Snapshot(), h => h.KeyId == 1).BlockedUntil);
    }

    [Fact]
    public async Task Blocked_for_60_seconds_when_no_retry_after_and_null_when_all_blocked()
    {
        _store.Add(1);
        var pool = Pool();
        var l = await Lease(pool);
        pool.Report(l, MightPulseStatus.QuotaExhausted, null);
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
        Assert.False(pool.AnyAvailable(CallPriority.Interactive, 0));
        _time.Advance(TimeSpan.FromSeconds(61));
        Assert.NotNull(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Retry_after_zero_still_blocks_the_key_for_a_second()
    {
        _store.Add(1);
        var pool = Pool();
        var l = await Lease(pool);
        pool.Report(l, MightPulseStatus.QuotaExhausted, TimeSpan.Zero);
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
        _time.Advance(TimeSpan.FromMilliseconds(900));
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
        _time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.NotNull(await pool.AcquireAsync("r", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Unauthorized_marks_key_invalid_and_disables_it()
    {
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "");
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", "kss_abcdef1234567890WXYZ");
        await store.AddAsync("other", "kss_zzzzzzzzzzzzzzzzzzzz1234");
        var pool = new ApiKeyPool(store, _time);
        await pool.ReloadAsync();

        pool.Report(pool.LeaseOf(id)!, MightPulseStatus.Unauthorized, null);
        Assert.DoesNotContain(pool.Snapshot(), h => h.KeyId == id); // gone from the pool at once

        await Eventually.UntilAsync(async () => (await store.ListAsync()).Single(r => r.Id == id).Invalid);
        var rec = (await store.ListAsync()).Single(r => r.Id == id);
        Assert.True(rec.Invalid);
        Assert.False(rec.Enabled);
    }

    [Fact]
    public async Task Forbidden_skips_the_key_for_that_kind_only_and_keeps_it_valid()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(900)); // key 1 would win on quota
        pool.LeaseOf(2)!.Governor.Observe(Day(100));

        pool.Report(pool.LeaseOf(1)!, MightPulseStatus.Forbidden, null, "kvk:2585");

        Assert.Equal(2, (await Lease(pool, "kvk:100")).KeyId); // refused kind goes to the other key
        Assert.Equal(1, (await Lease(pool, "player:governor:1")).KeyId); // everything else still uses key 1
        Assert.Contains(pool.Snapshot(), h => h.KeyId == 1);
        Assert.False(pool.RefusedEverywhere("kvk:1"));
        await Task.Delay(50);
        Assert.Empty(_store.MarkedInvalid);
    }

    [Fact]
    public async Task Kind_refused_by_every_key_reports_it()
    {
        _store.Add(1);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.Report(pool.LeaseOf(1)!, MightPulseStatus.Forbidden, null, "events:2585");

        Assert.Null(await pool.AcquireAsync("events:1", CallPriority.Interactive, 0, default));
        Assert.True(pool.RefusedEverywhere("events:1"));
        Assert.NotNull(await pool.AcquireAsync("kingdom:1", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Enabling_a_rejected_key_clears_rejected()
    {
        using var f = new SiteFactory().WithConfig("MightPulse:ApiKey", "");
        var store = f.Services.GetRequiredService<ApiKeyStore>();
        var id = await store.AddAsync("main", "kss_abcdef1234567890WXYZ");
        await store.MarkInvalidAsync(id);

        await store.SetEnabledAsync(id, true);

        var rec = (await store.ListAsync()).Single(r => r.Id == id);
        Assert.True(rec.Enabled);
        Assert.False(rec.Invalid);
    }

    [Fact]
    public async Task Five_unavailable_results_open_that_keys_breaker_only()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        var one = pool.LeaseOf(1)!;
        for (var i = 0; i < 5; i++)
            pool.Report(one, MightPulseStatus.Unavailable, null);

        var snap = pool.Snapshot();
        Assert.True(snap.Single(h => h.KeyId == 1).BreakerOpen);
        Assert.False(snap.Single(h => h.KeyId == 2).BreakerOpen);
        for (var i = 0; i < 4; i++)
            Assert.Equal(2, (await Lease(pool, "r" + i)).KeyId);
    }

    [Fact]
    public async Task Background_refused_when_account_remaining_at_or_below_reserve()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(1000));
        pool.LeaseOf(2)!.Governor.Observe(Day(1500));

        Assert.Null(await pool.AcquireAsync("r", CallPriority.Background, 3000, default));
        Assert.False(pool.AnyAvailable(CallPriority.Background, 3000));
        Assert.NotNull(await pool.AcquireAsync("r", CallPriority.Interactive, 3000, default));
        Assert.True(pool.AnyAvailable(CallPriority.Interactive, 3000));
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Background, 2000, default));
        Assert.NotNull(await pool.AcquireAsync("r", CallPriority.Background, 1000, default));
    }

    [Fact]
    public async Task In_flight_background_calls_cannot_use_the_interactive_account_reserve()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(101));

        var leases = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
            pool.AcquireAsync("resource:" + i, CallPriority.Background, 100, default)));

        var reserved = Assert.Single(leases.OfType<ApiKeyLease>());
        Assert.NotNull(await pool.AcquireAsync("interactive", CallPriority.Interactive, 100, default));
        pool.Abort(reserved);
    }

    [Fact]
    public async Task A_new_key_does_not_make_low_account_quota_unknown()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(10));
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Background, 3000, default));
    }

    [Fact]
    public async Task Daily_room_returns_after_the_upstream_reset()
    {
        _store.Add(1);
        using var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(new(null, null, null, 5000, 0, _time.GetUtcNow().AddMinutes(1)));
        Assert.Null(await pool.AcquireAsync("r", CallPriority.Background, 100, default));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(await pool.AcquireAsync("r", CallPriority.Background, 100, default));
    }

    [Fact]
    public async Task Reload_keeps_state_of_surviving_keys_and_picks_up_new_ones()
    {
        _store.Add(1).Add(2);
        var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(321));
        _store.Add(3);
        await pool.ReloadAsync();

        var snap = pool.Snapshot();
        Assert.Equal([1, 2, 3], snap.Select(h => h.KeyId).Order());
        Assert.Equal(321, snap.Single(h => h.KeyId == 1).Latest!.RemainingDay);
    }

    [Fact]
    public async Task Changed_event_reloads_the_pool()
    {
        _store.Add(1);
        var pool = Pool();
        await pool.ReloadAsync();
        _store.Add(2);
        _store.Raise();
        await Eventually.UntilAsync(() => pool.Snapshot().Count >= 2);
        Assert.Equal(2, pool.Snapshot().Count);
    }

    [Fact]
    public async Task Snapshot_never_contains_the_secret()
    {
        _store.Add(1, "kss_supersecretvalue");
        var pool = Pool();
        await pool.ReloadAsync();
        var text = string.Join("|", pool.Snapshot().Select(h => h.ToString()));
        Assert.DoesNotContain("supersecret", text);
    }

    [Fact]
    public async Task Success_touches_the_key()
    {
        _store.Add(1);
        var pool = Pool();
        var l = await Lease(pool);
        pool.Report(l, MightPulseStatus.Ok, null);
        await Eventually.UntilAsync(() => _store.Touched.Count > 0);
        Assert.Equal([1], _store.Touched);
    }

    [Fact]
    public async Task Concurrent_calls_spread_to_new_keys_and_release_their_slots()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        var first = await pool.AcquireAsync("player:1", CallPriority.Background, 0, default, maxConcurrentPerKey: 1);
        var second = await pool.AcquireAsync("player:2", CallPriority.Background, 0, default, maxConcurrentPerKey: 1);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.KeyId, second.KeyId);
        Assert.Null(await pool.AcquireAsync("player:3", CallPriority.Background, 0, default, maxConcurrentPerKey: 1));
        pool.Report(first, MightPulseStatus.Ok, null);
        Assert.Equal(first.KeyId, (await pool.AcquireAsync("player:4", CallPriority.Background, 0, default, maxConcurrentPerKey: 1))?.KeyId);
        pool.Abort(second);
    }

    [Fact]
    public async Task Renaming_the_only_keys_group_preserves_governor_and_retry_block()
    {
        _store.Add(1, accountGroup: "old");
        using var pool = Pool();
        await pool.ReloadAsync();
        var lease = await Lease(pool);
        lease.Governor.Observe(Day(42));
        pool.Report(lease, MightPulseStatus.QuotaExhausted, TimeSpan.FromSeconds(30));

        _store.MoveToGroup(1, "new");
        await pool.ReloadAsync();

        Assert.Same(lease.Governor, pool.LeaseOf(1)!.Governor);
        Assert.Equal(42, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
        Assert.Null(await pool.AcquireAsync("other", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Splitting_group_carries_quota_and_inflight_429_to_moved_key()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        await pool.ReloadAsync();
        var lease = await Lease(pool, "player:1");
        lease.Governor.Observe(Day(42));

        _store.MoveToGroup(1, "other");
        await pool.ReloadAsync();
        Assert.NotSame(lease.Governor, pool.LeaseOf(1)!.Governor);
        Assert.Equal(42, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);

        pool.Report(lease, MightPulseStatus.QuotaExhausted, TimeSpan.FromSeconds(30));
        Assert.Null(await pool.AcquireAsync("player:2", CallPriority.Interactive, 0, default));
        Assert.NotNull(pool.LeaseOf(1)!.Governor.BlockedUntil);
    }

    [Fact]
    public async Task Merging_groups_keeps_stricter_quota_and_block()
    {
        _store.Add(1, accountGroup: "a").Add(2, accountGroup: "b");
        using var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(20));
        pool.LeaseOf(2)!.Governor.Observe(Day(100));
        pool.LeaseOf(1)!.Governor.Block(TimeSpan.FromSeconds(20));

        _store.MoveToGroup(1, "b");
        await pool.ReloadAsync();

        Assert.Same(pool.LeaseOf(1)!.Governor, pool.LeaseOf(2)!.Governor);
        Assert.Equal(20, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
        Assert.Null(await pool.AcquireAsync("player:1", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Splitting_an_entire_group_into_two_new_groups_does_not_share_the_governor()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(Day(50));

        _store.MoveToGroup(1, "a");
        _store.MoveToGroup(2, "b");
        await pool.ReloadAsync();

        Assert.NotSame(pool.LeaseOf(1)!.Governor, pool.LeaseOf(2)!.Governor);
        Assert.Equal(50, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
        Assert.Equal(50, pool.LeaseOf(2)!.Governor.Latest!.RemainingDay);
    }

    [Fact]
    public async Task Disabling_and_reenabling_the_only_key_keeps_its_quota_block()
    {
        _store.Add(1);
        using var pool = Pool();
        await pool.ReloadAsync();
        var governor = pool.LeaseOf(1)!.Governor;
        governor.Observe(Day(42));
        governor.Block(TimeSpan.FromSeconds(30));

        _store.SetEnabled(1, false);
        await pool.ReloadAsync();
        _store.SetEnabled(1, true);
        await pool.ReloadAsync();

        Assert.Same(governor, pool.LeaseOf(1)!.Governor);
        Assert.Equal(42, governor.Latest!.RemainingDay);
        Assert.Null(await pool.AcquireAsync("player:1", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Reusing_a_renamed_group_name_does_not_share_its_governor()
    {
        _store.Add(1, accountGroup: "old");
        using var pool = Pool();
        await pool.ReloadAsync();
        _store.MoveToGroup(1, "new");
        await pool.ReloadAsync();
        _store.Add(2, accountGroup: "old");
        await pool.ReloadAsync();

        Assert.NotSame(pool.LeaseOf(1)!.Governor, pool.LeaseOf(2)!.Governor);
    }

    [Fact]
    public async Task Splitting_and_merging_a_group_does_not_double_count_minute_reservations()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        await pool.ReloadAsync();
        for (var i = 0; i < 30; i++)
            Assert.NotNull(await pool.AcquireAsync("player:" + i, CallPriority.Interactive, 0, default));

        _store.MoveToGroup(1, "other");
        await pool.ReloadAsync();
        _store.MoveToGroup(1, "default");
        await pool.ReloadAsync();

        for (var i = 30; i < 60; i++)
            Assert.NotNull(await pool.AcquireAsync("player:" + i, CallPriority.Interactive, 0, default));
        Assert.Null(await pool.AcquireAsync("player:60", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Free_inflight_followup_returns_its_minute_slot_after_group_move()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        await pool.ReloadAsync();
        var followup = await pool.AcquireAsync("player:1", CallPriority.Interactive, 0, default);
        Assert.NotNull(followup);
        _store.MoveToGroup(1, "other");
        await pool.ReloadAsync();

        pool.Report(followup, MightPulseStatus.Ok, null, freeCall: true);
        pool.Report(pool.LeaseOf(2)!, MightPulseStatus.Forbidden, null, "player:blocked");

        for (var i = 0; i < 60; i++)
            Assert.NotNull(await pool.AcquireAsync("player:new:" + i, CallPriority.Interactive, 0, default));
        Assert.Null(await pool.AcquireAsync("player:extra", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Merging_an_expired_snapshot_does_not_exhaust_the_destination()
    {
        _store.Add(1, accountGroup: "old").Add(2, accountGroup: "new");
        using var pool = Pool();
        await pool.ReloadAsync();
        pool.LeaseOf(1)!.Governor.Observe(new(60, 0, _time.GetUtcNow().AddMinutes(-1), 5000, 0, _time.GetUtcNow().AddDays(-1)));
        pool.LeaseOf(2)!.Governor.Observe(new(60, 10, _time.GetUtcNow().AddMinutes(1), 5000, 100, _time.GetUtcNow().AddDays(1)));

        _store.MoveToGroup(1, "new");
        await pool.ReloadAsync();

        Assert.Equal(10, pool.LeaseOf(1)!.Governor.Latest!.RemainingMinute);
        Assert.Equal(100, pool.LeaseOf(1)!.Governor.Latest!.RemainingDay);
        Assert.NotNull(await pool.AcquireAsync("player:1", CallPriority.Interactive, 0, default));
    }

    [Fact]
    public async Task Unrelated_active_key_does_not_consume_an_idle_keys_concurrency_slot()
    {
        _store.Add(1).Add(2);
        using var pool = Pool();
        await pool.ReloadAsync();
        var first = await pool.AcquireAsync("player:1", CallPriority.Background, 0, default, maxConcurrentPerKey: 1);
        Assert.NotNull(first);
        pool.Report(pool.LeaseOf(1)!, MightPulseStatus.Forbidden, null, "kvk:1");

        var second = await pool.AcquireAsync("kvk:1", CallPriority.Background, 0, default, maxConcurrentPerKey: 1);

        Assert.Equal(2, second?.KeyId);
        pool.Abort(first);
        if (second is not null) pool.Abort(second);
    }

    [Fact]
    public async Task A_follow_up_of_a_queued_update_needs_no_room_for_the_whole_batch()
    {
        _store.Add(1);
        using var pool = Pool();
        var batch = new RequestCost(50);
        var first = await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: batch);
        Assert.NotNull(first);
        Assert.Null(await pool.AcquireAsync("players:3,4", CallPriority.Background, 0, default, cost: batch)); // 100 of 60 a minute
        pool.Report(first, MightPulseStatus.Ok, null, "players:1,2", updateQueued: true);

        var followUp = await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: batch); // free at the API
        Assert.NotNull(followUp);
        pool.Report(followUp, MightPulseStatus.Ok, null, "players:1,2", freeCall: true);
        Assert.Null(await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: batch)); // only the one after the update is free
    }

    [Fact]
    public async Task A_background_batch_goes_to_an_account_that_can_pay_for_it_above_the_reserve()
    {
        _store.Add(1, accountGroup: "a").Add(2, accountGroup: "b");
        using var pool = Pool();
        await pool.ReloadAsync();
        var reset = _time.GetUtcNow().AddHours(5);
        pool.LeaseOf(1)!.Governor.Observe(new(60, 60, _time.GetUtcNow().AddMinutes(1), 5000, 3_020, reset));
        pool.LeaseOf(2)!.Governor.Observe(new(60, 60, _time.GetUtcNow().AddMinutes(1), 5000, 3_010, reset));
        Assert.Null(await pool.AcquireAsync("players:2", CallPriority.Background, 3_000, default, cost: new RequestCost(50)));

        // Key 2 answered this list before, so it is asked first; it cannot pay for the list, and that must not end the search.
        pool.LeaseOf(1)!.Governor.Block(TimeSpan.FromSeconds(1));
        Assert.Equal(2, (await pool.AcquireAsync("players:3", CallPriority.Background, 3_000, default))?.KeyId);
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, (await pool.AcquireAsync("players:3", CallPriority.Background, 3_000, default, cost: new RequestCost(15)))?.KeyId);
    }

    [Fact]
    public async Task A_free_second_look_waits_for_the_account_that_owes_it()
    {
        _store.Add(1, accountGroup: "a").Add(2, accountGroup: "b");
        using var pool = Pool();
        var list = new RequestCost(12);
        var first = await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: list);
        pool.Report(first!, MightPulseStatus.Ok, null, "players:1,2", updateQueued: true);
        pool.LeaseOf(first!.KeyId)!.Governor.Block(TimeSpan.FromSeconds(10));

        Assert.Null(await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: list)); // the other account would charge 12
        Assert.True(pool.OnlyWaitsForTheMinute("players:1,2", CallPriority.Background, 0));
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(first.KeyId, (await pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: list))?.KeyId);
    }

    [Fact]
    public async Task A_free_second_look_is_not_held_back_by_the_share_paid_lists_may_use()
    {
        _store.Add(1);
        using var pool = Pool();
        Task<ApiKeyLease?> List(string key, int requests) =>
            pool.AcquireAsync(key, CallPriority.Background, 0, default, minuteSharePercent: 80, cost: new RequestCost(requests));
        var first = await List("players:1,2", 12);
        pool.Report(first!, MightPulseStatus.Ok, null, "players:1,2", updateQueued: true);
        Assert.NotNull(await List("players:3,4", 36)); // 48 of the 60 a minute, 80 %

        Assert.Null(await List("players:5", 1));
        Assert.NotNull(await List("players:1,2", 12)); // the paid work would otherwise keep it waiting until it is no longer free
    }

    [Fact]
    public async Task A_free_second_look_answered_with_a_429_is_still_owed_by_the_same_account_while_it_is_free()
    {
        _store.Add(1, accountGroup: "a").Add(2, accountGroup: "b");
        using var pool = Pool();
        Task<ApiKeyLease?> List() => pool.AcquireAsync("players:1,2", CallPriority.Background, 0, default, cost: new RequestCost(12));
        var first = await List();
        pool.Report(first!, MightPulseStatus.Ok, null, "players:1,2", updateQueued: true);

        _time.Advance(TimeSpan.FromMinutes(8));
        var second = await List();
        Assert.Equal(first!.KeyId, second?.KeyId);
        pool.Report(second!, MightPulseStatus.QuotaExhausted, TimeSpan.FromSeconds(10), "players:1,2");
        Assert.Null(await List()); // the other account would charge 12
        _time.Advance(TimeSpan.FromSeconds(10));
        var third = await List();
        Assert.Equal(first.KeyId, third?.KeyId);
        pool.Report(third!, MightPulseStatus.QuotaExhausted, TimeSpan.FromHours(1), "players:1,2");

        _time.Advance(TimeSpan.FromMinutes(2)); // ten minutes after the first call nothing is owed any more
        Assert.NotEqual(first.KeyId, (await List())!.KeyId);
    }
}
