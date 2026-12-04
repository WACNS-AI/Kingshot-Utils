namespace Kingshot_Utils.Features.Events;

/// <summary>A signed-up player the builder places. <see cref="Power"/> null: not known (MightPulse was down).</summary>
public sealed record LineupCandidate(string GovernorId, long? Power);

/// <summary>
/// One placement. <see cref="Team"/> 0 is the bench; a captain has <see cref="Row"/> 0. <see cref="Reason"/> says why,
/// for members (<c>Lineup.Reason.{value}</c>).
/// </summary>
public sealed record LineupSlot(string GovernorId, int Team, int Row, bool Captain, string Reason);

/// <summary>
/// The suggested lineup of a team event (main spec §7.17). Pure, so it is unit-tested on its own:
/// players are ordered by power (unknown power last, then sign-up order); the strongest <c>teams</c> become captains,
/// one per team; the rest are dealt to the teams in snake order (1..T, T..1, …) so team totals stay close, and within
/// a team to its rows the same snake way, strongest first. Players beyond the teams' places go to the bench.
/// </summary>
public static class LineupBuilder
{
    public const string ReasonCaptain = "captain";
    public const string ReasonTeam = "power";
    public const string ReasonBench = "bench";
    public const string ReasonOwner = "owner";

    public static IReadOnlyList<LineupSlot> Suggest(IReadOnlyList<LineupCandidate> players, int teams, int rows, int rowSize)
    {
        if (teams < 1 || rows < 1 || rowSize < 1)
            return players.Select(p => new LineupSlot(p.GovernorId, 0, 0, false, ReasonBench)).ToList();

        var ordered = players
            .Select((p, i) => (p, i))
            .OrderBy(x => x.p.Power is null)
            .ThenByDescending(x => x.p.Power ?? 0)
            .ThenBy(x => x.i)
            .Select(x => x.p)
            .ToList();

        var slots = new List<LineupSlot>();
        var captains = Math.Min(teams, ordered.Count);
        for (var t = 0; t < captains; t++)
            slots.Add(new LineupSlot(ordered[t].GovernorId, t + 1, 0, true, ReasonCaptain));

        var perTeam = rows * rowSize;
        var members = Enumerable.Range(0, teams).Select(_ => new List<LineupCandidate>()).ToList();
        var rest = ordered.Skip(captains).ToList();
        for (var k = 0; k < rest.Count; k++)
        {
            if (k >= teams * perTeam)
            {
                slots.Add(new LineupSlot(rest[k].GovernorId, 0, 0, false, ReasonBench));
                continue;
            }

            members[Snake(k, teams)].Add(rest[k]);
        }

        for (var t = 0; t < teams; t++)
        for (var j = 0; j < members[t].Count; j++)
            slots.Add(new LineupSlot(members[t][j].GovernorId, t + 1, Snake(j, rows) + 1, false, ReasonTeam));

        return slots;
    }

    /// <summary>0-based position of the k-th deal over n places in snake order: 0,1,…,n-1, n-1,…,0, 0,1,…</summary>
    internal static int Snake(int k, int n)
    {
        var round = k / n;
        var pos = k % n;
        return round % 2 == 0 ? pos : n - 1 - pos;
    }
}
