using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>The "only" flag of the roster filter row: one of quiet, joined or new members.</summary>
public enum RosterOnly
{
    None,
    Quiet,
    Joined,
    New,
}

/// <summary>
/// What the roster's filter form and sort headers ask for (spec S4 §4.6). <c>q</c> text, <c>r</c> rank chips, <c>tcMin</c> and <c>tcMax</c>,
/// <c>tier</c>, <c>only</c>, <c>sort</c> and <c>dir</c>. Every limit comes from <see cref="AllianceOptions"/>; the query never holds a number of its own.
/// </summary>
public sealed record RosterQuery(
    string Text,
    IReadOnlyList<int> Ranks,
    int? TcMin,
    int? TcMax,
    int? Tier,
    RosterOnly Only,
    RosterSort Sort,
    bool Descending
)
{
    /// <summary>The highest alliance rank chip (R1 to R5).</summary>
    public const int RankChipMax = 5;

    public static RosterQuery Default { get; } = new("", [], null, null, null, RosterOnly.None, RosterSort.Power, true);

    /// <summary>True when any filter (not the sort) narrows the roster.</summary>
    public bool IsFiltered => Text.Length > 0 || Ranks.Count > 0 || TcMin is not null || TcMax is not null || Tier is not null || Only != RosterOnly.None;

    /// <summary>True when the order is not the default (power, high to low): only then does a plain link need to spell it out.</summary>
    public bool HasCustomSort => Sort != RosterSort.Power || !Descending;

    /// <summary>How many filters are set (the "Filters (n)" button on a phone).</summary>
    public int FilterCount =>
        (Text.Length > 0 ? 1 : 0) + (Ranks.Count > 0 ? 1 : 0) + (TcMin is not null || TcMax is not null ? 1 : 0) + (Tier is not null ? 1 : 0) + (Only != RosterOnly.None ? 1 : 0);

    /// <summary>Reads the query string. Anything out of range is clamped or dropped, never an error: a stale link still opens.</summary>
    public static RosterQuery Parse(Func<string, string?> get, AllianceOptions o)
    {
        var sort = RosterPaging.ParseSort(get("sort"));
        var tcMin = ParseInt(get("tcMin"), 1, o.TcLevelMax);
        var tcMax = ParseInt(get("tcMax"), 1, o.TcLevelMax);
        if (tcMin is { } lo && tcMax is { } hi && lo > hi)
            (tcMin, tcMax) = (hi, lo);
        return new RosterQuery(
            CleanText(get("q"), o.FilterTextMax),
            ParseRanks(get("r")),
            tcMin,
            tcMax,
            ParseInt(get("tier"), 1, o.TierMax),
            (get("only")?.Trim().ToLowerInvariant()) switch
            {
                "quiet" => RosterOnly.Quiet,
                "joined" => RosterOnly.Joined,
                "new" => RosterOnly.New,
                _ => RosterOnly.None,
            },
            sort,
            RosterPaging.ParseDescending(get("dir"), sort)
        );
    }

    /// <summary>Drops what this visitor may not use: troop tiers (and sorting by them) without <c>player.troops</c>, the quiet flag without <c>history.quiet</c>.</summary>
    public RosterQuery Gated(bool tiersAllowed, bool quietAllowed)
    {
        var q = this;
        if (!tiersAllowed)
            q = q with { Tier = null, Sort = q.Sort == RosterSort.Tier ? RosterSort.Power : q.Sort, Descending = q.Sort == RosterSort.Tier ? true : q.Descending };
        if (!quietAllowed && q.Only == RosterOnly.Quiet)
            q = q with { Only = RosterOnly.None };
        return q;
    }

    private static int? ParseInt(string? s, int min, int max) =>
        int.TryParse(s?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? Math.Clamp(n, min, max) : null;

    private static IReadOnlyList<int> ParseRanks(string? s) =>
        (s ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
            .Where(n => n is >= 1 and <= RankChipMax)
            .Distinct()
            .Order()
            .ToList();

    /// <summary>Trimmed, control characters removed, spaces collapsed and cut to <paramref name="max"/> characters.</summary>
    public static string CleanText(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s))
            return "";
        var sb = new StringBuilder();
        var space = false;
        foreach (var c in s.Trim())
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }

            if (space)
                sb.Append(' ');
            space = false;
            sb.Append(c);
        }

        var text = sb.ToString();
        return text.Length > max ? text[..max].TrimEnd() : text;
    }

    /// <summary>
    /// The filter parameters that are set, in a fixed order. With <paramref name="withSort"/> the sort is added too (always spelled out, so a link
    /// opens in the order on screen, whatever the default is).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> Pairs(bool withSort)
    {
        var list = new List<KeyValuePair<string, string>>();
        void Add(string k, string v) => list.Add(new(k, v));
        if (Text.Length > 0)
            Add("q", Text);
        if (Ranks.Count > 0)
            Add("r", string.Join(',', Ranks));
        if (TcMin is { } lo)
            Add("tcMin", lo.ToString(CultureInfo.InvariantCulture));
        if (TcMax is { } hi)
            Add("tcMax", hi.ToString(CultureInfo.InvariantCulture));
        if (Tier is { } t)
            Add("tier", t.ToString(CultureInfo.InvariantCulture));
        if (Only != RosterOnly.None)
            Add("only", Only.ToString().ToLowerInvariant());
        if (withSort)
        {
            Add("sort", RosterPaging.SortKey(Sort));
            Add("dir", Descending ? "desc" : "asc");
        }

        return list;
    }

    /// <summary>"?a=b&amp;c=d" (empty without pairs) for the filters and, with <paramref name="withSort"/>, the sort. <paramref name="extra"/> comes first.</summary>
    public string QueryString(bool withSort, params (string Key, string Value)[] extra)
    {
        var pairs = extra.Select(e => new KeyValuePair<string, string>(e.Key, e.Value)).Concat(Pairs(withSort)).ToList();
        return pairs.Count == 0 ? "" : "?" + string.Join('&', pairs.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    }
}
