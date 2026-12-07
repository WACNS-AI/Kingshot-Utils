using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Input;

namespace Kingshot_Utils.Features.Search;

/// <summary>What a typed text is (S3 §5.4), in the order the rules are tried.</summary>
public enum QueryShape
{
    Empty,
    GovernorId,
    AllianceExact,
    KingdomNumber,
    Text,
}

/// <summary>
/// The parse of one query. <see cref="GovernorId"/> is set for a governor ID, <see cref="Kid"/> and <see cref="Tag"/> for the alliance exact form
/// ("240 NAM", "K240/NAM", "NAM 240") and <see cref="Kid"/> alone for a kingdom number ("240", "k240", "#240"). <see cref="Text"/> is the cleaned text.
/// </summary>
public sealed record ParsedQuery(QueryShape Shape, string Text, string? GovernorId = null, int? Kid = null, string? Tag = null)
{
    /// <summary>A bare kingdom number is also a kingdom (as is the kingdom of an exact alliance form); a governor id is never one.</summary>
    public bool KingdomShaped => Shape == QueryShape.KingdomNumber;
}

public static class SearchQueryParser
{
    public const int MaxLength = 100;
    private const int KingdomMaxDigits = 5;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    private static readonly Regex Forward = new(@"^(?:k)?(\d{1,5})\s*[/\s]\s*\[?([^\]\s/]{1,24})\]?$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Reverse = new(@"^\[?([^\]\s/]{1,24})\]?\s*[/\s]\s*(?:k)?(\d{1,5})$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Kingdom = new(@"^[k#]?(\d{1,5})$", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant, Timeout);

    /// <summary>The visitor's text, trimmed, control characters removed and capped at 100 characters.</summary>
    public static string Clean(string? q)
    {
        var text = new string((q ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length > MaxLength ? text[..MaxLength] : text;
    }

    public static ParsedQuery Parse(string? q)
    {
        var text = Clean(q);
        if (text.Length == 0)
            return new ParsedQuery(QueryShape.Empty, "");

        // 1. A governor ID.
        if (IdParsing.TryParseGovernorId(text, out var gid))
            return new ParsedQuery(QueryShape.GovernorId, text, GovernorId: gid);

        var ascii = AsciiDigits(text);

        // 2. An alliance by its exact form (kingdom and tag).
        if (TryExact(ascii, out var kid, out var tag))
            return new ParsedQuery(QueryShape.AllianceExact, text, Kid: kid, Tag: tag);

        // 3. A kingdom number: tested before the minimum length, so kingdoms 1 to 9 work.
        Match k;
        try
        {
            k = Kingdom.Match(ascii);
        }
        catch (RegexMatchTimeoutException)
        {
            return new ParsedQuery(QueryShape.Text, text);
        }

        if (k.Success && int.TryParse(k.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && k.Groups[1].Value.Length <= KingdomMaxDigits)
            return new ParsedQuery(QueryShape.KingdomNumber, text, Kid: number);

        // 4. Text.
        return new ParsedQuery(QueryShape.Text, text);
    }

    private static bool TryExact(string text, out int kid, out string tag)
    {
        kid = 0;
        tag = "";
        foreach (var (regex, kidGroup, tagGroup) in new[] { (Forward, 1, 2), (Reverse, 2, 1) })
        {
            Match m;
            try
            {
                m = regex.Match(text);
            }
            catch (RegexMatchTimeoutException)
            {
                continue; // odd input that takes too long is simply text
            }

            if (!m.Success)
                continue;
            if (!int.TryParse(m.Groups[kidGroup].Value, NumberStyles.None, CultureInfo.InvariantCulture, out kid) || kid <= 0)
                continue;
            if (!IdParsing.TryParseAllianceTag(m.Groups[tagGroup].Value, out tag))
                continue;
            return true;
        }

        return false;
    }

    /// <summary>Arabic-Indic and Eastern Arabic digits become ASCII digits.</summary>
    public static string AsciiDigits(string s)
    {
        if (!s.Any(c => c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9'))
            return s;
        return new string(s.Select(c => c is >= '\u0660' and <= '\u0669' ? (char)('0' + (c - '\u0660')) : c is >= '\u06F0' and <= '\u06F9' ? (char)('0' + (c - '\u06F0')) : c).ToArray());
    }

    /// <summary>
    /// A number typed in a filter field: digits (Arabic digits too), with an optional <c>k</c>, <c>m</c> or <c>b</c> suffix and a decimal point
    /// ("50M", "1.2b"). Null when it is not a non-negative number.
    /// </summary>
    public static long? ParseAmount(string? input)
    {
        var text = AsciiDigits((input ?? "").Trim().Replace(",", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal));
        if (text.Length == 0 || text.Length > 20)
            return null;
        long factor = 1;
        var last = char.ToLowerInvariant(text[^1]);
        if (last is 'k' or 'm' or 'b')
        {
            factor = last switch { 'k' => 1_000L, 'm' => 1_000_000L, _ => 1_000_000_000L };
            text = text[..^1];
        }

        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value < 0)
            return null;
        var total = value * factor;
        return total > long.MaxValue / 2 ? null : (long)total;
    }
}
