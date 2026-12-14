using System.Globalization;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>One kingdom as the stored list knows it: its latest stored snapshot, its 7-day growth and its KvK pairing (no API call).</summary>
/// <param name="Day">The snapshot day the figures come from.</param>
/// <param name="GrowthPct">7-day power growth in percent, from the stored copies or the API's own 7-day gain (<c>kingdoms.growth_basis</c>).</param>
/// <param name="PairedKid">The kingdom it is paired with in the current KvK, or null.</param>
public sealed record KingdomStoredRow(
    int Kid,
    string? Name,
    DateTime Day,
    long? Power,
    long? Players,
    long? Alliances,
    long? AgeDays,
    long? Active30d,
    long? PowerGain7d,
    int? PowerRank,
    double? GrowthPct,
    int? PairedKid
)
{
    /// <summary>Active 30-day players as a percent of all players; null without both.</summary>
    public double? ActivePct => Active30d is { } a && Players is > 0 ? a * 100d / Players.Value : null;
}

/// <summary>
/// The kingdoms list's query: a search text (a number prefix or a name part), one sort key and direction, and range filters.
/// Parsing never fails: a value that does not read is treated as not set, so a stale or hand-edited link still shows rows.
/// </summary>
public sealed record KingdomListFilter(
    string? Query,
    string Sort,
    bool Descending,
    long? PowerMin,
    long? PowerMax,
    long? PlayersMin,
    long? PlayersMax,
    long? AgeMin,
    long? AgeMax,
    double? ActiveMin
)
{
    public const string SortPower = "power";
    public const string SortPlayers = "players";
    public const string SortAge = "age";
    public const string SortGrowth = "growth";
    public const string SortActive = "active";
    public const string SortRank = "rank";

    public static readonly IReadOnlyList<string> Sorts = [SortPower, SortPlayers, SortAge, SortGrowth, SortActive, SortRank];

    private static readonly Regex CompactPattern = new(@"^\s*([0-9]+(?:\.[0-9]+)?)\s*([kmbt])?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public bool HasRangeFilters =>
        PowerMin is not null || PowerMax is not null || PlayersMin is not null || PlayersMax is not null || AgeMin is not null || AgeMax is not null || ActiveMin is not null;

    /// <summary>Reads the list's query string values. The rank sort defaults to the best rank first; every other sort to the highest first.</summary>
    public static KingdomListFilter Parse(
        string? q,
        string? sort,
        string? dir,
        string? powerMin,
        string? powerMax,
        string? playersMin,
        string? playersMax,
        string? ageMin,
        string? ageMax,
        string? activeMin
    )
    {
        var key = Sorts.Contains(sort ?? string.Empty, StringComparer.Ordinal) ? sort! : SortPower;
        var descending = dir switch
        {
            "asc" => false,
            "desc" => true,
            _ => key != SortRank,
        };
        var query = string.IsNullOrWhiteSpace(q) ? null : AsciiDigits(q.Trim());
        return new KingdomListFilter(
            query,
            key,
            descending,
            ParseCompact(powerMin),
            ParseCompact(powerMax),
            ParseCompact(playersMin),
            ParseCompact(playersMax),
            ParseCompact(ageMin),
            ParseCompact(ageMax),
            ParsePercent(activeMin)
        );
    }

    /// <summary>A number with an optional K, M, B or T suffix ("1.5B" is 1,500,000,000); null when it does not read or is negative.</summary>
    public static long? ParseCompact(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var m = CompactPattern.Match(AsciiDigits(text));
        if (!m.Success || !decimal.TryParse(m.Groups[1].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            return null;
        var scale = m.Groups[2].Success
            ? char.ToUpperInvariant(m.Groups[2].Value[0]) switch
            {
                'K' => 1_000m,
                'M' => 1_000_000m,
                'B' => 1_000_000_000m,
                _ => 1_000_000_000_000m,
            }
            : 1m;
        // Check the range before multiplying: a huge typed number times the suffix overflows decimal, and parsing never fails.
        if (number > long.MaxValue / scale)
            return null;
        return (long)Math.Floor(number * scale);
    }

    /// <summary>Arabic-Indic and Persian digits as ASCII digits; every other character unchanged.</summary>
    public static string AsciiDigits(string text)
    {
        if (text.All(char.IsAscii))
            return text;
        return string.Create(
            text.Length,
            text,
            static (span, src) =>
            {
                for (var i = 0; i < src.Length; i++)
                {
                    var c = src[i];
                    span[i] = c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660'))
                        : c is >= '\u06F0' and <= '\u06F9' ? (char)('0' + (c - '\u06F0'))
                        : c;
                }
            }
        );
    }

    /// <summary>A percent such as "40" (0 to 100); null when it does not read.</summary>
    public static double? ParsePercent(string? text) =>
        decimal.TryParse(text is null ? null : AsciiDigits(text), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 100 ? (double)p : null;

    /// <summary>The rows that pass every filter, in the sort order (kingdoms with no value for the sort key last; ties by kingdom number).</summary>
    public IReadOnlyList<KingdomStoredRow> Apply(IEnumerable<KingdomStoredRow> rows)
    {
        var filtered = rows.Where(Matches).ToList();
        var keyed = filtered.Select(r => (Row: r, Value: SortValue(r))).ToList();
        var withValue = keyed.Where(x => x.Value is not null);
        var withoutValue = keyed.Where(x => x.Value is null).Select(x => x.Row).OrderBy(r => r.Kid);
        var sorted = (Descending ? withValue.OrderByDescending(x => x.Value).ThenBy(x => x.Row.Kid) : withValue.OrderBy(x => x.Value).ThenBy(x => x.Row.Kid))
            .Select(x => x.Row);
        return sorted.Concat(withoutValue).ToList();
    }

    private double? SortValue(KingdomStoredRow r) =>
        Sort switch
        {
            SortPlayers => r.Players,
            SortAge => r.AgeDays,
            SortGrowth => r.GrowthPct,
            SortActive => r.ActivePct,
            SortRank => r.PowerRank,
            _ => r.Power,
        };

    private bool Matches(KingdomStoredRow r)
    {
        if (Query is { } text)
        {
            var byNumber = text.All(char.IsAsciiDigit);
            var hit = byNumber
                ? r.Kid.ToString(CultureInfo.InvariantCulture).StartsWith(text, StringComparison.Ordinal)
                : (r.Name?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!hit)
                return false;
        }

        return InRange(r.Power, PowerMin, PowerMax)
            && InRange(r.Players, PlayersMin, PlayersMax)
            && InRange(r.AgeDays, AgeMin, AgeMax)
            && (ActiveMin is not { } minActive || (r.ActivePct is { } active && active >= minActive));
    }

    private static bool InRange(long? value, long? min, long? max)
    {
        if (min is null && max is null)
            return true;
        if (value is not { } v)
            return false;
        return (min is null || v >= min) && (max is null || v <= max);
    }
}
