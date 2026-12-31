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

    [Fact]
    public void A_batch_takes_one_minute_slot_per_id()
    {
        var g = Gov();
        g.Observe(new(60, 60, _time.GetUtcNow().AddMinutes(1), 5000, 5000, null));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(50)));
        Assert.Null(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(11))); // 61 of 60
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(10)));
    }

    [Fact]
    public void A_call_the_account_has_no_room_for_is_not_sent()
    {
        var g = Gov();
        g.Observe(new(60, 20, _time.GetUtcNow().AddMinutes(1), 5000, 5000, null));
        Assert.Null(g.TryReserve(CallPriority.Interactive, 9, 100, 0, new RequestCost(50))); // the API would refuse it and block the account
        Assert.NotNull(g.TryReserve(CallPriority.Interactive, 9, 100, 0, new RequestCost(20)));
    }

    [Fact]
    public void Calls_on_their_way_count_in_full_against_the_visitors_daily_reserve()
    {
        var g = Gov();
        g.Observe(new(360, 360, _time.GetUtcNow().AddMinutes(1), 30_000, 3_100, _time.GetUtcNow().AddHours(5)));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 3_000, new RequestCost(50)));
        Assert.Null(g.TryReserve(CallPriority.Background, 9, 100, 3_000, new RequestCost(51)));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 3_000, new RequestCost(50)));
    }

    [Fact]
    public void A_call_that_uses_up_the_minute_keeps_the_account_until_the_minute_ends()
    {
        var g = Gov();
        g.Observe(new(360, 90, _time.GetUtcNow().AddSeconds(20), 30_000, 30_000, null));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 80, 0, new RequestCost(100, UsesUpMinute: true))); // 100 members, not held to the 90 left
        Assert.Null(g.TryReserve(CallPriority.Interactive, 9, 100)); // 101 of 360 by our count, but nothing is left of the minute
        _time.Advance(TimeSpan.FromSeconds(20));
        Assert.NotNull(g.TryReserve(CallPriority.Interactive, 9, 100));
    }

    [Fact]
    public void The_answer_to_a_call_that_uses_up_the_minute_says_what_is_really_left()
    {
        var g = Gov();
        g.Observe(new(360, 300, _time.GetUtcNow().AddSeconds(40), 30_000, 30_000, null));
        var whole = g.TryReserve(CallPriority.Background, 9, 80, 0, new RequestCost(100, UsesUpMinute: true));
        g.Observe(new(360, 299, _time.GetUtcNow().AddSeconds(40), 30_000, 29_999, null)); // billed as one after all
        g.Complete(whole!.Value);
        Assert.NotNull(g.TryReserve(CallPriority.Interactive, 9, 100));
    }

    [Fact]
    public void Background_calls_leave_room_in_the_accounts_minute_for_the_ones_still_on_their_way()
    {
        var g = Gov();
        g.Observe(new(60, 20, _time.GetUtcNow().AddMinutes(1), 5000, 5000, null)); // 40 were used before this site started
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(12)));
        Assert.Null(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(12))); // 24 of the 20 left: a 429 for everyone
        Assert.NotNull(g.TryReserve(CallPriority.Interactive, 9, 100));
    }

    [Fact]
    public void A_running_call_the_last_answer_already_counted_is_not_taken_off_twice()
    {
        var g = Gov();
        var reset = _time.GetUtcNow().AddMinutes(1);
        g.Observe(new(100, 60, reset, 5000, 5000, null));
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(48))); // stays open, waiting for the update
        var visitor = g.TryReserve(CallPriority.Interactive, 9, 100);
        g.Observe(new(100, 11, reset, 5000, 4951, null), visitor!.Value); // 60 - 48 - 1
        g.Complete(visitor.Value);

        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(8)));
        Assert.Null(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(4))); // that answer did not know about the 8
        Assert.NotNull(g.TryReserve(CallPriority.Background, 9, 100, 0, new RequestCost(3)));
    }

    [Fact]
    public void Room_today_is_told_apart_from_a_spent_minute_and_a_long_block()
    {
        var g = Gov();
        g.Observe(new(60, 0, _time.GetUtcNow().AddMinutes(1), 5000, 3_001, _time.GetUtcNow().AddHours(5)));
        Assert.False(g.CanSpend(CallPriority.Background, 3_000));
        Assert.True(g.HasRoomToday(CallPriority.Background, 3_000));
        Assert.False(g.HasRoomToday(CallPriority.Background, 3_001));
        g.Block(TimeSpan.FromSeconds(30));
        Assert.True(g.HasRoomToday(CallPriority.Background, 0));
        g.Block(TimeSpan.FromHours(5)); // the day's limit
        Assert.False(g.HasRoomToday(CallPriority.Background, 0));
    }
}
