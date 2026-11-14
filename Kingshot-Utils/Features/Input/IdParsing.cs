using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.Input;

/// <summary>
/// Turns what people type or paste (often from the game, often on an Arabic keyboard) into the IDs the API takes.
/// Arabic-Indic (U+0660–0669) and Eastern Arabic (U+06F0–06F9) digits become ASCII before validation.
/// </summary>
public static class IdParsing
{
    public const int GovernorIdMinDigits = 5;
    public const int GovernorIdMaxDigits = 12;
    public const int KingdomIdMaxDigits = 6;
    public const int KingdomIdMaxValue = 999_999; // the largest KingdomIdMaxDigits-digit number
    public const int AllianceTagMaxLength = 10;
    public const int MaxCompareIds = 50;

    /// <summary>Trims, removes inner spaces, normalizes digits, then requires 5–12 ASCII digits.</summary>
    public static bool TryParseGovernorId(string? input, out string id)
    {
        id = string.Empty;
        if (input is null)
            return false;

        var normalized = NormalizeDigits(RemoveWhitespace(input));
        if (normalized.Length is < GovernorIdMinDigits or > GovernorIdMaxDigits || !AllAsciiDigits(normalized))
            return false;

        id = normalized;
        return true;
    }

    /// <summary>Same normalization as a governor ID; 1–6 digits and a value above zero.</summary>
    public static bool TryParseKingdomId(string? input, out int kid)
    {
        kid = 0;
        if (input is null)
            return false;

        var normalized = NormalizeDigits(RemoveWhitespace(input));
        if (normalized.Length is < 1 or > KingdomIdMaxDigits || !AllAsciiDigits(normalized))
            return false;

        var value = int.Parse(normalized, NumberStyles.None, CultureInfo.InvariantCulture);
        if (value <= 0)
            return false;

        kid = value;
        return true;
    }

    /// <summary>The range <see cref="TryParseKingdomId"/> accepts: above zero and at most six digits.</summary>
    public static bool IsValidKingdomId(int kid) => kid is > 0 and <= KingdomIdMaxValue;

    /// <summary>Trims; 1–10 characters; case is kept because tags are case-sensitive in the game.</summary>
    public static bool TryParseAllianceTag(string? input, out string tag)
    {
        tag = string.Empty;
        var trimmed = input?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > AllianceTagMaxLength)
            return false;

        tag = trimmed;
        return true;
    }

    /// <summary>
    /// Splits on commas (Latin or Arabic), whitespace and newlines, keeps the valid governor IDs in input order,
    /// drops duplicates and returns at most <paramref name="max"/>.
    /// </summary>
    public static IReadOnlyList<string> ParseGovernorIdList(string? input, int max = MaxCompareIds)
    {
        if (string.IsNullOrWhiteSpace(input) || max <= 0)
            return [];

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ids = new List<string>();
        foreach (
            var token in input
                .Split([',', '،', ';'], StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(part => part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        )
        {
            if (!TryParseGovernorId(token, out var id) || !seen.Add(id))
                continue;
            ids.Add(id);
            if (ids.Count == max)
                break;
        }

        return ids;
    }

    private static string RemoveWhitespace(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (!char.IsWhiteSpace(c))
                sb.Append(c);
        }

        return sb.ToString();
    }

    private static string NormalizeDigits(string s)
    {
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                >= '٠' and <= '٩' => (char)('0' + (chars[i] - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (chars[i] - '۰')),
                _ => chars[i],
            };
        }

        return new string(chars);
    }

    private static bool AllAsciiDigits(string s)
    {
        foreach (var c in s)
        {
            if (!char.IsAsciiDigit(c))
                return false;
        }

        return true;
    }
}
