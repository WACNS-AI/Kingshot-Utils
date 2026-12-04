namespace Kingshot_Utils.Features.Events;

public sealed record LineupMember(Signup Signup, LineupSlot Slot);

/// <param name="Rows">Index 0 is row 1.</param>
/// <param name="TotalPower">Sum of the known powers in the team, captain included.</param>
public sealed record LineupTeam(int Number, LineupMember? Captain, IReadOnlyList<IReadOnlyList<LineupMember>> Rows, long TotalPower);

/// <param name="Unplaced">Signed up after the lineup was made: neither in a team nor on the bench.</param>
public sealed record LineupVm(IReadOnlyList<LineupTeam> Teams, IReadOnlyList<LineupMember> Bench, IReadOnlyList<Signup> Unplaced)
{
    public bool IsEmpty => Teams.All(t => t.Captain is null && t.Rows.All(r => r.Count == 0)) && Bench.Count == 0;

    /// <summary>
    /// Groups the slots into teams and rows for display. A slot that no longer fits the type (it was given fewer teams or
    /// rows since) shows on the bench; slots of withdrawn players are skipped.
    /// </summary>
    public static LineupVm Arrange(EventType type, IReadOnlyList<Signup> signups, IReadOnlyList<LineupSlot> slots)
    {
        var byId = signups.ToDictionary(s => s.GovernorId);
        var placed = new HashSet<string>();
        var bench = new List<LineupMember>();
        var captains = new LineupMember?[type.Teams];
        var rows = Enumerable
            .Range(0, type.Teams)
            .Select(_ => Enumerable.Range(0, type.RowsPerTeam).Select(_ => new List<LineupMember>()).ToList())
            .ToList();

        foreach (var slot in slots)
        {
            if (!byId.TryGetValue(slot.GovernorId, out var s))
                continue;
            placed.Add(slot.GovernorId);
            var m = new LineupMember(s, slot);
            var t = slot.Team - 1;
            if (t < 0 || t >= type.Teams)
                bench.Add(m);
            else if (slot.Captain && captains[t] is null)
                captains[t] = m;
            else if (slot.Row >= 1 && slot.Row <= type.RowsPerTeam)
                rows[t][slot.Row - 1].Add(m);
            else
                bench.Add(m);
        }

        static long Power(LineupMember? m) => m?.Signup.Power ?? 0;

        var teams = Enumerable
            .Range(0, type.Teams)
            .Select(t =>
            {
                var r = rows[t].Select(x => (IReadOnlyList<LineupMember>)x.OrderByDescending(Power).ToList()).ToList();
                return new LineupTeam(t + 1, captains[t], r, Power(captains[t]) + r.SelectMany(x => x).Sum(Power));
            })
            .ToList();
        return new LineupVm(teams, bench.OrderByDescending(Power).ToList(), signups.Where(s => !placed.Contains(s.GovernorId)).ToList());
    }
}
