using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.Features.Sensitive;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary>The seven who-to-hit rules of spec S5 4.3.1, one at a time.</summary>
public class KvkTargetsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    private static readonly TargetRules Rules = new(Pool: 100, MinPower: 0, MaxAgeMinutes: 240, Shown: 15, ShowBurning: true);

    private static DossierPlayer P(
        int rank,
        long power,
        ShieldKind? kind = ShieldKind.None,
        int ageMinutes = 10,
        string tag = "AAA",
        string? name = null,
        bool hidden = false
    )
    {
        ShieldState? shield = kind is { } k
            ? new ShieldState(k, k == ShieldKind.None ? null : Now.AddHours(2), Now.AddMinutes(-ageMinutes), TimeSpan.FromMinutes(60))
            : null;
        return new DossierPlayer(rank, rank, rank.ToString(), name ?? "P" + rank, tag, power, 25, hidden, shield, shield?.DataAsOfUtc);
    }

    private static IReadOnlyList<int> Ranks(IEnumerable<DossierPlayer> rows) => rows.Select(r => r.Rank).ToList();

    [Fact]
    public void Only_the_pool_is_searched()
    {
        var board = Enumerable.Range(1, 30).Select(i => P(i, 1000 - i)).ToList();
        var r = KvkTargets.Select(board, Rules with { Pool = 20, Shown = 50 }, Now);
        Assert.Equal(Enumerable.Range(1, 20), Ranks(r.Confirmed));
    }

    [Fact]
    public void Opted_out_players_are_dropped_not_listed_as_unconfirmed()
    {
        var r = KvkTargets.Select([P(1, 900, hidden: true), P(2, 800, kind: null, hidden: true), P(3, 700)], Rules, Now);
        Assert.Equal([3], Ranks(r.Confirmed));
        Assert.Empty(r.Unconfirmed);
    }

    [Fact]
    public void Players_below_the_power_floor_are_not_targets()
    {
        var r = KvkTargets.Select([P(1, 900), P(2, 100), P(3, 50, kind: null)], Rules with { MinPower = 500 }, Now);
        Assert.Equal([1], Ranks(r.Confirmed));
        Assert.Empty(r.Unconfirmed);
    }

    [Fact]
    public void A_fresh_copy_with_no_shield_confirms_and_a_fresh_shield_excludes()
    {
        var r = KvkTargets.Select([P(1, 900, ShieldKind.Shield), P(2, 800, ShieldKind.None)], Rules, Now);
        Assert.Equal([2], Ranks(r.Confirmed));
        Assert.Empty(r.Unconfirmed);
    }

    [Fact]
    public void An_old_or_missing_copy_is_unconfirmed_and_never_ranked()
    {
        var r = KvkTargets.Select(
            [P(1, 900, ShieldKind.None, ageMinutes: 241), P(2, 800, kind: null), P(3, 700, ShieldKind.Shield, ageMinutes: 500), P(4, 600)],
            Rules,
            Now
        );
        Assert.Equal([4], Ranks(r.Confirmed));
        Assert.Equal([1, 2, 3], Ranks(r.Unconfirmed));
    }

    [Fact]
    public void A_copy_exactly_at_the_limit_still_confirms()
    {
        var r = KvkTargets.Select([P(1, 900, ShieldKind.None, ageMinutes: 240)], Rules, Now);
        Assert.Equal([1], Ranks(r.Confirmed));
    }

    [Fact]
    public void Confirmed_targets_are_ordered_by_power_then_tag_then_name_and_cut_to_the_limit()
    {
        var board = new[]
        {
            P(1, 500, tag: "ZZZ"),
            P(2, 900),
            P(3, 500, tag: "AAA", name: "b"),
            P(4, 500, tag: "AAA", name: "a"),
            P(5, 100),
        };
        var r = KvkTargets.Select(board, Rules with { Shown = 4 }, Now);
        Assert.Equal([2, 4, 3, 1], Ranks(r.Confirmed));
    }

    [Fact]
    public void Burning_players_stay_while_the_setting_is_on()
    {
        var board = new[] { P(1, 900, ShieldKind.Burn), P(2, 800) };
        Assert.Equal([1, 2], Ranks(KvkTargets.Select(board, Rules, Now).Confirmed));
        Assert.Equal([2], Ranks(KvkTargets.Select(board, Rules with { ShowBurning = false }, Now).Confirmed));
    }

    [Fact]
    public void The_limit_is_carried_for_the_unconfirmed_heading()
    {
        Assert.Equal(240, KvkTargets.Select([], Rules, Now).MaxAgeMinutes);
    }
}
