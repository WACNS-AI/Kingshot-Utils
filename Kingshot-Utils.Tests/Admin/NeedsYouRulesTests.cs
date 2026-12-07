using Kingshot_Utils.Features.AdminSite;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The pure severity, snooze, sort and age rules of the Needs you queue.</summary>
public class NeedsYouRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static NeedsYouItem Item(string key, QueueSeverity severity, int count = 1, DateTime? oldest = null) =>
        new(key, "g", severity, "Queue.Claims.Open", [count.ToString()], count, oldest, "/admin/claims", "Queue.Action.Open");

    [Fact]
    public void A_claim_is_a_warn_until_it_is_older_than_the_limit_then_bad()
    {
        Assert.Equal(QueueSeverity.Warn, QueueRules.Claims(Now.AddHours(-72), Now, 72));
        Assert.Equal(QueueSeverity.Bad, QueueRules.Claims(Now.AddHours(-73), Now, 72));
        Assert.Equal(QueueSeverity.Warn, QueueRules.Claims(null, Now, 72));
    }

    [Fact]
    public void A_removal_request_turns_bad_after_the_promised_days()
    {
        Assert.Equal(QueueSeverity.Warn, QueueRules.Removals(Now.AddDays(-7), Now, 7));
        Assert.Equal(QueueSeverity.Bad, QueueRules.Removals(Now.AddDays(-8), Now, 7));
    }

    [Theory]
    [InlineData(9, 9, 10, 50, null)] // too few calls to judge
    [InlineData(100, 49, 10, 50, null)] // under the share
    [InlineData(100, 50, 10, 50, QueueSeverity.Warn)] // at the share
    [InlineData(20, 20, 10, 50, QueueSeverity.Bad)] // everything failed
    [InlineData(100, 0, 10, 50, null)]
    [InlineData(0, 0, 1, 1, null)]
    public void Call_failures_need_enough_calls_and_the_share(int total, int failed, int min, int percent, QueueSeverity? expected) =>
        Assert.Equal(expected, QueueRules.CallFailures(total, failed, min, percent));

    [Theory]
    [InlineData(9, 20, null)] // under the minimum
    [InlineData(10, 100, QueueSeverity.Warn)] // at the minimum, 10 percent
    [InlineData(30, 100, QueueSeverity.Bad)] // 30 percent
    [InlineData(10, 20, QueueSeverity.Bad)]
    public void Redeem_failures_warn_at_the_minimum_and_turn_bad_at_the_share(int failed, int attempts, QueueSeverity? expected) =>
        Assert.Equal(expected, QueueRules.Redeem(failed, attempts, 10, 30));

    [Fact]
    public void A_source_that_never_read_or_read_long_ago_is_stale()
    {
        Assert.True(QueueRules.SourceIsStale(null, Now, 24));
        Assert.True(QueueRules.SourceIsStale(Now.AddHours(-24), Now, 24));
        Assert.False(QueueRules.SourceIsStale(Now.AddHours(-23), Now, 24));
    }

    [Fact]
    public void A_snooze_hides_until_the_time_passes_or_the_count_grows()
    {
        var snooze = new QueueSnooze("k", Now.AddHours(1), 3, "owner", Now);
        Assert.True(QueueRules.IsSnoozed(snooze, Item("k", QueueSeverity.Warn, 3), Now));
        Assert.True(QueueRules.IsSnoozed(snooze, Item("k", QueueSeverity.Warn, 2), Now));
        Assert.False(QueueRules.IsSnoozed(snooze, Item("k", QueueSeverity.Warn, 4), Now)); // grew
        Assert.False(QueueRules.IsSnoozed(snooze, Item("k", QueueSeverity.Warn, 3), Now.AddHours(1))); // time passed
        Assert.False(QueueRules.IsSnoozed(null, Item("k", QueueSeverity.Warn), Now));
    }

    [Fact]
    public void Sort_puts_bad_first_then_oldest_first_with_no_age_last()
    {
        var sorted = QueueRules.Sort(
            [
                Item("info", QueueSeverity.Info, oldest: Now.AddDays(-9)),
                Item("warn-new", QueueSeverity.Warn, oldest: Now.AddHours(-1)),
                Item("warn-none", QueueSeverity.Warn),
                Item("bad", QueueSeverity.Bad, oldest: Now.AddHours(-2)),
                Item("warn-old", QueueSeverity.Warn, oldest: Now.AddDays(-3)),
            ]
        );
        Assert.Equal(["bad", "warn-old", "warn-new", "warn-none", "info"], sorted.Select(i => i.Key));
    }

    [Theory]
    [InlineData(5, "Minutes", 5)]
    [InlineData(90, "Hours", 1)]
    [InlineData(60 * 47, "Hours", 47)]
    [InlineData(60 * 24 * 3, "Days", 3)]
    public void Age_picks_minutes_hours_or_days(int minutes, string unit, int value) =>
        Assert.Equal((unit, value), QueueRules.Age(Now.AddMinutes(-minutes), Now));

    [Fact]
    public void A_manager_does_not_get_items_that_lead_to_owner_only_pages()
    {
        var result = new NeedsYouResult(
            [Item("claims.open", QueueSeverity.Warn) with { Href = "/admin/claims" }, Item("codes.pending", QueueSeverity.Warn) with { Href = "/admin/gift-codes" }],
            [],
            [],
            Now
        );
        Assert.Equal(["claims.open", "codes.pending"], result.For(true).Items.Select(i => i.Key));
        Assert.Equal(["codes.pending"], result.For(false).Items.Select(i => i.Key));
        Assert.Equal(1, result.For(false).Attention);
    }
}
