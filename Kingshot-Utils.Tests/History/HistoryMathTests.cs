using Kingshot_Utils.History;

namespace Kingshot_Utils.Tests.History;

public class HistoryMathTests
{
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static Point P(int month, int day, long? v) => new(D(month, day), v);

    [Fact]
    public void Change_uses_nearest_baseline_at_or_before_the_window()
    {
        Point[] series = [P(11, 1, 100), P(11, 6, 150), P(11, 14, 200)];
        Assert.Equal(50, HistoryMath.Change(series, D(11, 14), 7));
    }

    [Fact]
    public void Change_without_baseline_in_tolerance_is_null()
    {
        Point[] series = [P(10, 1, 100), P(11, 14, 200)];
        Assert.Null(HistoryMath.Change(series, D(11, 14), 7));
    }

    [Fact]
    public void Change_ignores_null_values()
    {
        Point[] series = [P(11, 6, 120), P(11, 7, null), P(11, 14, 200)];
        Assert.Equal(80, HistoryMath.Change(series, D(11, 14), 7));
    }

    [Fact]
    public void Change_without_a_current_value_is_null()
    {
        Point[] series = [P(11, 7, 100), P(11, 14, null)];
        Assert.Null(HistoryMath.Change(series, D(11, 14), 7));
        Assert.Null(HistoryMath.Change([], D(11, 14), 7));
    }

    [Fact]
    public void Change_can_be_zero_when_values_are_equal()
    {
        Point[] series = [P(11, 7, 100), P(11, 14, 100)];
        Assert.Equal(0, HistoryMath.Change(series, D(11, 14), 7));
    }

    [Fact]
    public void Roster_diff_reports_joined_and_left()
    {
        var diff = HistoryMath.RosterDiff(new HashSet<long> { 1, 2, 3 }, new HashSet<long> { 2, 3, 4 });
        Assert.Equal([new RosterChange(1, false), new RosterChange(4, true)], diff);
    }

    [Fact]
    public void Inactive_when_power_flat_for_the_whole_window()
    {
        var flat = Enumerable.Range(7, 8).Select(d => P(11, d, 500)).ToList();
        Assert.True(HistoryMath.PossiblyInactive(flat, D(11, 14), 7));

        var moved = flat.Take(7).Append(P(11, 14, 501)).ToList();
        Assert.False(HistoryMath.PossiblyInactive(moved, D(11, 14), 7));

        var shortSpan = Enumerable.Range(12, 3).Select(d => P(11, d, 500)).ToList();
        Assert.False(HistoryMath.PossiblyInactive(shortSpan, D(11, 14), 7));
    }

    [Fact]
    public void Renames_lists_each_change_once()
    {
        (DateOnly, string?)[] names = [(D(11, 1), "A"), (D(11, 2), "A"), (D(11, 3), "B"), (D(11, 4), "B"), (D(11, 5), "A")];
        Assert.Equal([new NameChange(D(11, 3), "A", "B"), new NameChange(D(11, 5), "B", "A")], HistoryMath.Renames(names));
    }

    [Fact]
    public void Renames_skip_missing_names()
    {
        (DateOnly, string?)[] names = [(D(11, 1), "A"), (D(11, 2), null), (D(11, 3), "A")];
        Assert.Empty(HistoryMath.Renames(names));
    }
}
