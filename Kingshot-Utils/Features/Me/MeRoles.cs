using System.Globalization;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Features.Me;

/// <summary>Reads the alliance role from the stored player copy, and the Me settings that are lists or maps.</summary>
public static partial class MeRoles
{
    [GeneratedRegex(@"^\s*R([1-5])\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabelPattern();

    /// <summary>
    /// A raw rank found in <paramref name="rankMap"/> wins (the owner's escape hatch). Otherwise the label <c>R1</c> to <c>R5</c>
    /// (any case); otherwise a raw rank of 1 to 5; otherwise <see cref="AllianceRole.Unknown"/>.
    /// </summary>
    public static AllianceRole Parse(string? rankLabel, int? rank, IReadOnlyDictionary<int, AllianceRole>? rankMap = null)
    {
        if (rank is { } raw && rankMap is not null && rankMap.TryGetValue(raw, out var mapped))
            return mapped;
        if (rankLabel is not null && LabelPattern().Match(rankLabel) is { Success: true } m)
            return (AllianceRole)int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return rank is >= 1 and <= 5 ? (AllianceRole)rank.Value : AllianceRole.Unknown;
    }

    /// <summary>Parses <c>9=R5, 8=R4</c>. Entries that do not read as <c>number=R1..R5</c> are skipped.</summary>
    public static IReadOnlyDictionary<int, AllianceRole> ParseRankMap(string? text)
    {
        var map = new Dictionary<int, AllianceRole>();
        foreach (var part in (text ?? "").Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            if (!int.TryParse(part[..eq].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var raw))
                continue;
            var role = Parse(part[(eq + 1)..], null);
            if (role != AllianceRole.Unknown)
                map[raw] = role;
        }
        return map;
    }

    /// <summary>The known verification methods in <paramref name="text"/> (comma separated); unknown names are dropped.</summary>
    public static IReadOnlySet<string> ParseMethods(string? text) =>
        (text ?? "")
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(m => m.ToLowerInvariant())
            .Where(VerificationMethods.IsKnown)
            .ToHashSet(StringComparer.Ordinal);

    public static bool IsValidRankMap(string? text) =>
        string.IsNullOrWhiteSpace(text)
        || (text ?? "")
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(p => p.Contains('=') && ParseRankMap(p).Count == 1);

    public static bool IsValidMethods(string? text) =>
        (text ?? "")
            .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(m => VerificationMethods.IsKnown(m.ToLowerInvariant()));
}
