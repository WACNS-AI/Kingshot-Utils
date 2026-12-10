using Kingshot_Utils.Paging;

namespace Kingshot_Utils.Features.Alliances;

/// <summary>The columns an alliance roster can be sorted by. The query string spells them power, kills, tc, rank, name.</summary>
public enum RosterSort
{
    Power,
    Kills,
    TownCenter,
    Rank,
    Name,
    Delta7,
    Tier,
}

/// <summary>
/// Sorts and pages an alliance roster. Sorting happens here, on the whole roster, so the page shows the right rows.
/// Nulls sort last in both directions, ties break by governor id ascending, so every page is stable.
/// </summary>
public static class RosterPaging
{
    public static RosterSort ParseSort(string? s) =>
        s?.Trim().ToLowerInvariant() switch
        {
            "kills" => RosterSort.Kills,
            "tc" => RosterSort.TownCenter,
            "rank" => RosterSort.Rank,
            "name" => RosterSort.Name,
            "delta7" => RosterSort.Delta7,
            "tier" => RosterSort.Tier,
            _ => RosterSort.Power,
        };

    /// <summary>"asc" or "desc"; anything else takes the column's default (descending for numbers, ascending for rank and name).</summary>
    public static bool ParseDescending(string? dir, RosterSort sort) =>
        dir?.Trim().ToLowerInvariant() switch
        {
            "asc" => false,
            "desc" => true,
            _ => DefaultDescending(sort),
        };

    public static bool DefaultDescending(RosterSort sort) => sort is RosterSort.Power or RosterSort.Kills or RosterSort.TownCenter or RosterSort.Delta7 or RosterSort.Tier;

    /// <summary>The query-string spelling of a sort column (the inverse of <see cref="ParseSort"/>).</summary>
    public static string SortKey(RosterSort sort) =>
        sort switch
        {
            RosterSort.Kills => "kills",
            RosterSort.TownCenter => "tc",
            RosterSort.Rank => "rank",
            RosterSort.Name => "name",
            RosterSort.Delta7 => "delta7",
            RosterSort.Tier => "tier",
            _ => "power",
        };

    /// <summary>
    /// The request that shows a whole roster on one page when it has at most <paramref name="showAllMax"/> members (an alliance
    /// holds 100 at most in the game); above that the normal page request applies and the pager returns.
    /// </summary>
    public static PageRequest RequestFor(int rosterCount, int showAllMax, int? page, int pageSize) =>
        rosterCount > 0 && rosterCount <= showAllMax ? new PageRequest(1, rosterCount) : PageRequest.From(page, pageSize);

    /// <summary>
    /// The query that reproduces the current order on a link (share, copy): empty when the order is the default (power, high to low).
    /// </summary>
    public static string SortQuery(RosterSort sort, bool descending) =>
        sort == RosterSort.Power && descending ? "" : "?sort=" + SortKey(sort) + "&dir=" + (descending ? "desc" : "asc");

    public static Paged<AllianceMemberVm> Page(
        IReadOnlyList<AllianceMemberVm> roster,
        RosterSort sort,
        bool descending,
        PageRequest request
    ) => Paged<AllianceMemberVm>.Of(Order(roster, sort, descending).Skip(request.Offset).Take(request.Size).ToList(), roster.Count, request);

    /// <summary>The whole roster in the order of <paramref name="sort"/>; nulls last in both directions, ties by governor id.</summary>
    public static List<AllianceMemberVm> Order(IReadOnlyList<AllianceMemberVm> roster, RosterSort sort, bool descending) =>
        sort switch
        {
            RosterSort.Kills => ByNumber(roster, m => m.Kills, descending),
            RosterSort.TownCenter => ByNumber(roster, m => m.TownCenterLevel, descending),
            RosterSort.Rank => ByNumber(roster, m => m.AllianceRank, descending),
            RosterSort.Name => ByName(roster, m => m.NickName, descending),
            RosterSort.Delta7 => ByNumber(roster, m => m.Delta7, descending),
            RosterSort.Tier => ByNumber(roster, m => m.BestTier, descending),
            _ => ByNumber(roster, m => m.Power, descending),
        };

    private static List<AllianceMemberVm> ByNumber<TKey>(
        IReadOnlyList<AllianceMemberVm> roster,
        Func<AllianceMemberVm, TKey?> key,
        bool descending
    )
        where TKey : struct
    {
        var present = roster.Where(m => key(m).HasValue);
        var ordered = descending ? present.OrderByDescending(m => key(m)!.Value) : present.OrderBy(m => key(m)!.Value);
        return Finish(ordered, roster.Where(m => !key(m).HasValue));
    }

    private static List<AllianceMemberVm> ByName(
        IReadOnlyList<AllianceMemberVm> roster,
        Func<AllianceMemberVm, string?> key,
        bool descending
    )
    {
        var present = roster.Where(m => !string.IsNullOrWhiteSpace(key(m)));
        var ordered = descending
            ? present.OrderByDescending(m => key(m), StringComparer.OrdinalIgnoreCase)
            : present.OrderBy(m => key(m), StringComparer.OrdinalIgnoreCase);
        return Finish(ordered, roster.Where(m => string.IsNullOrWhiteSpace(key(m))));
    }

    /// <summary>Ties break by governor id, numerically (9 before 10), and members without the sort value come last.</summary>
    private static List<AllianceMemberVm> Finish(IOrderedEnumerable<AllianceMemberVm> ranked, IEnumerable<AllianceMemberVm> unranked) =>
        ranked
            .ThenBy(m => m.GovernorId.Length)
            .ThenBy(m => m.GovernorId, StringComparer.Ordinal)
            .Concat(unranked.OrderBy(m => m.GovernorId.Length).ThenBy(m => m.GovernorId, StringComparer.Ordinal))
            .ToList();
}
