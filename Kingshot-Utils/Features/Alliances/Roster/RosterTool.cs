using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>The filtered roster in order, with the two figures the power bars need.</summary>
/// <param name="TopPower">The strongest member's power in the filtered set (that bar is full width).</param>
/// <param name="MedianPower">The median power of the filtered set, computed once for the median marker.</param>
public sealed record RosterView(IReadOnlyList<AllianceMemberVm> Sorted, long? TopPower, long? MedianPower);

/// <summary>
/// The roster tool (spec S4 §6.4): pure, no I/O. It runs on the in-memory roster after privacy masking: filter, then sort. The extras
/// (7-day change, tier, flags) are already on the rows; a member without a value is "not available" and a filter on that value leaves it out.
/// </summary>
public static class RosterTool
{
    public static RosterView Run(IReadOnlyList<AllianceMemberVm> roster, RosterQuery query)
    {
        var filtered = Filter(roster, query);
        var sorted = RosterPaging.Order(filtered, query.Sort, query.Descending);
        var powers = filtered.Where(m => m.Power is not null).Select(m => m.Power!.Value).Order().ToList();
        return new RosterView(sorted, powers.Count > 0 ? powers[^1] : null, Median(powers));
    }

    public static IReadOnlyList<AllianceMemberVm> Filter(IReadOnlyList<AllianceMemberVm> roster, RosterQuery q)
    {
        if (!q.IsFiltered)
            return roster;
        var text = Fold(q.Text);
        return roster
            .Where(m => text.Length == 0 || Fold(m.NickName).Contains(text, StringComparison.Ordinal))
            .Where(m => q.Ranks.Count == 0 || (m.AllianceRank is { } r && q.Ranks.Contains(r)))
            .Where(m => q.TcMin is not { } lo || (m.TownCenterLevel is { } tc && tc >= lo))
            .Where(m => q.TcMax is not { } hi || (m.TownCenterLevel is { } tc2 && tc2 <= hi))
            .Where(m => q.Tier is not { } tier || (m.BestTier is { } t && t >= tier))
            .Where(m =>
                q.Only switch
                {
                    RosterOnly.Quiet => m.Quiet,
                    RosterOnly.Joined => m.Joined,
                    RosterOnly.New => m.IsNew,
                    _ => true,
                }
            )
            .ToList();
    }

    /// <summary>The middle value, or the mean of the two middle ones; null for an empty list. Expects ascending input.</summary>
    public static long? Median(IReadOnlyList<long> ascending)
    {
        if (ascending.Count == 0)
            return null;
        var mid = ascending.Count / 2;
        return ascending.Count % 2 == 1 ? ascending[mid] : (ascending[mid - 1] + ascending[mid]) / 2;
    }

    /// <summary>Case and accent insensitive form of a name for "contains": decomposed, marks removed, lower case.</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>The power bar width in percent: the member's power against the strongest in the set; null without a power.</summary>
    public static double? BarPercent(long? power, long? top) => power is { } p && top is > 0 ? Math.Round(Math.Clamp(p * 100.0 / top.Value, 0, 100), 1) : null;
}
