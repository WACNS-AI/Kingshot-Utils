using Kingshot_Utils.Features.History;

namespace Kingshot_Utils.Features.BearHunt;

/// <summary>One recorded hunt. <see cref="Trap"/> is the owner's trap number, when the alliance runs more than one.</summary>
public sealed record Hunt(long Id, DateTime HuntUtc, long? EventId, int? Trap, string? Note, DateTime UpdatedUtc);

/// <summary>
/// One player's line in a hunt. <see cref="Joined"/> null means attendance was not marked. <see cref="PlayerKey"/> is
/// the governor ID when known, otherwise <c>name:</c> + the trimmed, lower-cased name.
/// </summary>
public sealed record HuntEntry(
    long Id,
    long HuntId,
    string PlayerKey,
    string? GovernorId,
    string? Name,
    bool Expected,
    bool? Joined,
    long? Damage,
    int? Rank,
    int? Row
)
{
    public static string KeyFor(string? governorId, string? name) =>
        !string.IsNullOrWhiteSpace(governorId) ? governorId.Trim() : "name:" + (name ?? "").Trim().ToLowerInvariant();
}

/// <summary>The owner's thresholds (Admin → Bear Hunt).</summary>
public sealed record BearHuntRules(
    int TopCount,
    int MinHunts,
    int FrontRows,
    int UnreliableBelowPercent,
    int PromotionAttendancePercent,
    int PromotionGrowthPercent
)
{
    public static BearHuntRules From(Settings.SiteSettings s) =>
        new(
            s.BearHuntTopCount,
            s.BearHuntMinHunts,
            s.BearHuntFrontRows,
            s.BearHuntUnreliableBelowPercent,
            s.BearHuntPromotionAttendancePercent,
            s.BearHuntPromotionGrowthPercent
        );
}

/// <summary>Who a line is about: governor ID when known, and the latest name the owner recorded.</summary>
public sealed record HuntPlayer(string Key, string? GovernorId, string? Name);

/// <summary>Counted: hunts with attendance marked where the player was expected or joined. Rate is null with none counted.</summary>
public sealed record PlayerAttendance(HuntPlayer Player, int Counted, int Joined, int? RatePercent);

public sealed record Contributor(HuntPlayer Player, long TotalDamage, int Hunts, long BestDamage);

public sealed record UnreliablePlayer(HuntPlayer Player, int FrontCounted, int FrontJoined, int RatePercent);

/// <summary>GrowthPercent is null when the earlier average was 0.</summary>
public sealed record PromotionCandidate(
    HuntPlayer Player,
    int RatePercent,
    long EarlierAverage,
    long LaterAverage,
    int? GrowthPercent,
    int? LatestRow
);

/// <summary>One hunt's headline numbers. TotalDamage is null when no damage was entered.</summary>
public sealed record HuntSummary(Hunt Hunt, int Expected, int Joined, int Marked, long? TotalDamage);

public sealed record BearHuntReport(
    IReadOnlyList<HuntSummary> Hunts,
    IReadOnlyList<PlayerAttendance> Attendance,
    IReadOnlyList<Contributor> TopContributors,
    IReadOnlyList<Point> Trend,
    IReadOnlyList<UnreliablePlayer> Unreliable,
    IReadOnlyList<PromotionCandidate> Promotion
);

/// <summary>The Bear Hunt views (main spec §7.14), computed from the hunts in the owner's window. Pure.</summary>
public static class BearHuntStats
{
    public static HuntSummary Summarize(Hunt hunt, IEnumerable<HuntEntry> entries)
    {
        var list = entries.Where(e => e.HuntId == hunt.Id).ToList();
        var damages = list.Where(e => e.Damage is not null).Select(e => e.Damage!.Value).ToList();
        return new HuntSummary(
            hunt,
            list.Count(e => e.Expected),
            list.Count(e => e.Joined == true),
            list.Count(e => e.Joined is not null),
            damages.Count == 0 ? null : damages.Sum()
        );
    }

    public static BearHuntReport Build(IReadOnlyList<Hunt> hunts, IReadOnlyList<HuntEntry> entries, BearHuntRules rules)
    {
        var order = hunts.OrderBy(h => h.HuntUtc).ThenBy(h => h.Id).ToList();
        var position = order.Select((h, i) => (h.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var lines = entries.Where(e => position.ContainsKey(e.HuntId)).OrderBy(e => position[e.HuntId]).ToList();
        var byPlayer = lines.GroupBy(e => e.PlayerKey).ToList();

        HuntPlayer Who(IGrouping<string, HuntEntry> g) =>
            new(g.Key, g.LastOrDefault(e => e.GovernorId is not null)?.GovernorId, g.LastOrDefault(e => e.Name is not null)?.Name);

        static bool Counts(HuntEntry e) => e.Joined is not null && (e.Expected || e.Joined == true);

        static int Percent(int part, int whole) => (int)Math.Round(part * 100.0 / whole, MidpointRounding.AwayFromZero);

        var attendance = byPlayer
            .Select(g =>
            {
                var counted = g.Count(Counts);
                var joined = g.Count(e => Counts(e) && e.Joined == true);
                return new PlayerAttendance(Who(g), counted, joined, counted == 0 ? null : Percent(joined, counted));
            })
            .OrderByDescending(a => a.RatePercent ?? -1)
            .ThenByDescending(a => a.Counted)
            .ThenBy(a => a.Player.Name ?? a.Player.Key, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var attendanceByKey = attendance.ToDictionary(a => a.Player.Key);

        var top = byPlayer
            .Select(g =>
            {
                var d = g.Where(e => e.Damage is not null).Select(e => e.Damage!.Value).ToList();
                return (g, d);
            })
            .Where(x => x.d.Count > 0)
            .Select(x => new Contributor(Who(x.g), x.d.Sum(), x.d.Count, x.d.Max()))
            .OrderByDescending(c => c.TotalDamage)
            .ThenBy(c => c.Player.Key, StringComparer.Ordinal)
            .Take(Math.Max(0, rules.TopCount))
            .ToList();

        var trend = order
            .GroupBy(h => DateOnly.FromDateTime(h.HuntUtc))
            .Select(day =>
            {
                var ids = day.Select(h => h.Id).ToHashSet();
                var d = lines.Where(e => ids.Contains(e.HuntId) && e.Damage is not null).Select(e => e.Damage!.Value).ToList();
                return new Point(day.Key, d.Count == 0 ? null : d.Sum());
            })
            .ToList();

        var minHunts = Math.Max(1, rules.MinHunts);
        bool Front(int? row) => row is { } r && r >= 1 && r <= rules.FrontRows;

        var unreliable = byPlayer
            .Select(g =>
            {
                var front = g.Where(e => Front(e.Row) && Counts(e)).ToList();
                return (g, counted: front.Count, joined: front.Count(e => e.Joined == true));
            })
            .Where(x => x.counted >= minHunts && x.joined * 100 < rules.UnreliableBelowPercent * x.counted)
            .Select(x => new UnreliablePlayer(Who(x.g), x.counted, x.joined, Percent(x.joined, x.counted)))
            .OrderBy(u => u.RatePercent)
            .ThenByDescending(u => u.FrontCounted)
            .ToList();

        var promotion = new List<PromotionCandidate>();
        foreach (var g in byPlayer)
        {
            var a = attendanceByKey[g.Key];
            var latestRow = g.Last().Row;
            if (a.Counted < minHunts || Front(latestRow) || a.Joined * 100 < rules.PromotionAttendancePercent * a.Counted)
                continue;
            var d = g.Where(e => e.Damage is not null).Select(e => e.Damage!.Value).ToList();
            if (d.Count < 2)
                continue;
            var half = d.Count / 2;
            var earlier = (long)d.Take(half).Average();
            var later = (long)d.Skip(d.Count - half).Average();
            if (later <= earlier)
                continue;
            int? growth = earlier == 0 ? null : (int)Math.Min(int.MaxValue, Math.Round((later - earlier) * 100.0 / earlier));
            if (growth is { } gp && gp < rules.PromotionGrowthPercent)
                continue;
            promotion.Add(new PromotionCandidate(Who(g), a.RatePercent ?? 0, earlier, later, growth, latestRow));
        }

        return new BearHuntReport(
            order.AsEnumerable().Reverse().Select(h => Summarize(h, lines)).ToList(),
            attendance,
            top,
            trend,
            unreliable,
            promotion.OrderByDescending(p => p.GrowthPercent ?? int.MaxValue).ToList()
        );
    }
}
