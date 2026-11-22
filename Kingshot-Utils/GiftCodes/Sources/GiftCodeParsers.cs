using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.GiftCodes.Sources;

/// <summary>A code a source lists, with the expiry it gives (null when it gives none).</summary>
public sealed record FoundCode(string Code, DateTime? ExpiresUtc);

/// <summary>Where a section-style parser starts and stops reading, set per source by the owner.</summary>
public sealed record SourceOptions(string? StartMarker, string? EndMarker);

/// <summary>Reads the codes out of one kind of source page. Pure: no I/O, so each kind is unit-tested on a saved page.</summary>
public interface IGiftCodeParser
{
    /// <summary>The value stored in <c>gift_code_sources.kind</c>.</summary>
    string Kind { get; }

    /// <summary>Whether the owner must give start and end markers for a source of this kind.</summary>
    bool UsesMarkers { get; }

    IReadOnlyList<FoundCode> Parse(string body, SourceOptions options, DateTimeOffset now);
}

/// <summary>The parsers the app ships; a source names one by <see cref="IGiftCodeParser.Kind"/>.</summary>
public sealed class GiftCodeParsers(IEnumerable<IGiftCodeParser> parsers)
{
    private readonly IReadOnlyList<IGiftCodeParser> _all = parsers.ToList();

    public IReadOnlyList<string> Kinds => _all.Select(p => p.Kind).ToList();

    public IGiftCodeParser? Find(string? kind) => _all.FirstOrDefault(p => string.Equals(p.Kind, kind, StringComparison.Ordinal));
}

/// <summary>Visible text of an HTML page, one line per block element.</summary>
public static partial class HtmlText
{
    [GeneratedRegex("<!--[\\s\\S]*?-->")]
    private static partial Regex Comments();

    [GeneratedRegex("<(script|style|noscript|template|svg)\\b[\\s\\S]*?</\\1\\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex Invisible();

    [GeneratedRegex(
        "<br\\s*/?>|</(p|div|li|h[1-6]|tr|td|th|section|article|ul|ol|header|footer|table|blockquote|pre)\\s*>",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex BlockEnds();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();

    public static IReadOnlyList<string> Lines(string html)
    {
        var s = Comments().Replace(html, " ");
        s = Invisible().Replace(s, " ");
        s = BlockEnds().Replace(s, "\n");
        s = Tags().Replace(s, " ");
        return s.Split('\n')
            .Select(line => Spaces().Replace(WebUtility.HtmlDecode(line), " ").Trim())
            .Where(line => line.Length > 0)
            .ToList();
    }
}

/// <summary>Shared helpers: what a code token looks like and how sources write dates.</summary>
internal static partial class CodeText
{
    /// <summary>Words that start lines inside a code section but are never codes.</summary>
    private static readonly HashSet<string> NotCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACTIVE",
        "EXPIRED",
        "EXPIRES",
        "COPY",
        "COPIED",
        "NEW",
        "CODE",
        "CODES",
        "GIFT",
        "GIFTCODE",
        "GIFTCODES",
        "NOTE",
        "UPDATE",
        "UPDATED",
        "REDEEM",
        "REWARD",
        "REWARDS",
        "SHARE",
        "KINGSHOT",
        "ADVERTISEMENT",
        "LATEST",
        "WORKING",
        "VALID",
        "CURRENT",
        "LOADING",
        "CONTINUE",
        "MORE",
    };

    [GeneratedRegex("^[A-Za-z0-9_-]{4,40}$")]
    private static partial Regex Token();

    [GeneratedRegex("\\d")]
    private static partial Regex Digit();

    /// <summary>
    /// A line's leading word when it looks like a code: has a digit, or is a run of capitals (5 or more). Plain words
    /// at the start of a sentence ("Here", "Note") are not codes.
    /// </summary>
    public static bool LooksLikeCode(string token) =>
        Token().IsMatch(token)
        && !NotCodes.Contains(token)
        && (Digit().IsMatch(token) || token.Length >= 5 && token.All(c => char.IsAsciiLetterUpper(c) || c is '_' or '-'));

    public static bool IsLoneToken(string line) => Token().IsMatch(line);

    [GeneratedRegex("(\\d)(st|nd|rd|th)\\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ordinals();

    private static readonly string[] DateFormats = ["MMMM d yyyy", "MMM d yyyy", "d MMMM yyyy", "d MMM yyyy", "M/d/yyyy", "yyyy-MM-dd"];

    /// <summary>A written date ("December 31, 2026", "31st Dec 2026", "12/31/2026") as the end of that day, UTC.</summary>
    public static DateTime? EndOfDay(string text)
    {
        var cleaned = Ordinals().Replace(text, "$1").Replace(",", " ").Trim();
        cleaned = Regex.Replace(cleaned, "\\s+", " ");
        return DateTime.TryParseExact(
            cleaned,
            DateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out var day
        )
            ? DateTime.SpecifyKind(day.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Utc)
            : null;
    }
}

/// <summary>
/// Kingshot.net's gift-code page: the "Active Gift Codes" section lists each code on its own line followed by
/// "Expires in N days", "Expires in N hours", "Expires: M/D/YYYY" or "No expiry announced". Stops at "Expired codes".
/// </summary>
public sealed partial class KingshotNetParser : IGiftCodeParser
{
    public string Kind => "kingshot-net";
    public bool UsesMarkers => false;

    [GeneratedRegex("^Expires in (\\d+) (day|days|hour|hours|minute|minutes)\\b", RegexOptions.IgnoreCase)]
    private static partial Regex ExpiresIn();

    [GeneratedRegex("^Expires:?\\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ExpiresOn();

    public IReadOnlyList<FoundCode> Parse(string body, SourceOptions options, DateTimeOffset now)
    {
        var lines = HtmlText.Lines(body);
        var start = IndexOf(lines, 0, l => l.Equals("Active Gift Codes", StringComparison.OrdinalIgnoreCase));
        if (start < 0)
            return [];
        var end = IndexOf(
            lines,
            start + 1,
            l =>
                l.StartsWith("Expired codes", StringComparison.OrdinalIgnoreCase)
                || l.StartsWith("How to Redeem", StringComparison.OrdinalIgnoreCase)
        );
        if (end < 0)
            end = lines.Count;

        var found = new List<FoundCode>();
        for (var i = start + 1; i < end - 1; i++)
        {
            if (!CodeText.IsLoneToken(lines[i]))
                continue;
            var next = lines[i + 1];
            DateTime? expires;
            if (next.StartsWith("No expiry", StringComparison.OrdinalIgnoreCase))
                expires = null;
            else if (ExpiresIn().Match(next) is { Success: true } m)
            {
                var n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                var unit = m.Groups[2].Value.ToLowerInvariant();
                expires =
                    unit.StartsWith("day", StringComparison.Ordinal) ? now.UtcDateTime.Date.AddDays(n + 1).AddSeconds(-1)
                    : unit.StartsWith("hour", StringComparison.Ordinal) ? now.UtcDateTime.AddHours(n)
                    : now.UtcDateTime.AddMinutes(n);
            }
            else if (ExpiresOn().Match(next) is { Success: true } on && CodeText.EndOfDay(on.Groups[1].Value) is { } day)
                expires = day;
            else
                continue; // a lone word that is not followed by an expiry line is not a code entry ("Advertisement")

            if (found.All(f => !f.Code.Equals(lines[i], StringComparison.OrdinalIgnoreCase)))
                found.Add(new FoundCode(lines[i], expires is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null));
        }

        return found;
    }

    private static int IndexOf(IReadOnlyList<string> lines, int from, Func<string, bool> match)
    {
        for (var i = from; i < lines.Count; i++)
            if (match(lines[i]))
                return i;
        return -1;
    }
}

/// <summary>
/// Kingshot Optimizer's gift-code page (kingshotoptimizer.com/gift-codes/): each active code is a <c>&lt;code&gt;</c>
/// element (with a Copy button and its rewards) between the "Active codes" heading and the next heading ("How to
/// redeem", then "Expired codes", whose codes are also <c>&lt;code&gt;</c> elements and are never read). The page gives
/// no expiry dates.
/// </summary>
public sealed partial class KingshotOptimizerParser : IGiftCodeParser
{
    public string Kind => "kingshot-optimizer";
    public bool UsesMarkers => false;

    [GeneratedRegex("<h([1-6])\\b[^>]*>\\s*Active\\s+(?:gift\\s+)?codes\\s*</h\\1\\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ActiveHeading();

    [GeneratedRegex("<h[1-6]\\b", RegexOptions.IgnoreCase)]
    private static partial Regex NextHeading();

    [GeneratedRegex("<code\\b[^>]*>\\s*([^<]+?)\\s*</code\\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex CodeElement();

    public IReadOnlyList<FoundCode> Parse(string body, SourceOptions options, DateTimeOffset now)
    {
        if (ActiveHeading().Match(body) is not { Success: true } heading)
            return [];
        var from = heading.Index + heading.Length;
        var end = NextHeading().Match(body, from) is { Success: true } next ? next.Index : body.Length;

        var found = new List<FoundCode>();
        foreach (Match m in CodeElement().Matches(body[from..end]))
        {
            var code = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (CodeText.IsLoneToken(code) && found.All(f => !f.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                found.Add(new FoundCode(code, null));
        }

        return found;
    }
}

/// <summary>
/// A page with a heading above a list of codes (most code-list articles). Reads the lines after the owner's start
/// marker up to the end marker (or at most <see cref="MaxLines"/> lines), taking each line's leading code-like word
/// and an expiry written after it ("expires December 31, 2026"). Nothing is read without a start marker.
/// </summary>
public sealed partial class SectionListParser : IGiftCodeParser
{
    public const int MaxLines = 80;

    public string Kind => "section-list";
    public bool UsesMarkers => true;

    [GeneratedRegex("^[•*·▪\\-–—\\s]+")]
    private static partial Regex Bullets();

    [GeneratedRegex("^`?([A-Za-z0-9_-]{4,40})`?(?=$|[\\s:(–—|,])")]
    private static partial Regex Leading();

    [GeneratedRegex(
        "expir\\w*[^0-9A-Za-z]*(?:on\\s+)?(\\d{1,2}(?:st|nd|rd|th)?\\s+[A-Za-z]+,?\\s+\\d{4}|[A-Za-z]+\\s+\\d{1,2}(?:st|nd|rd|th)?,?\\s+\\d{4}|\\d{1,2}/\\d{1,2}/\\d{4})",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex Expiry();

    public IReadOnlyList<FoundCode> Parse(string body, SourceOptions options, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(options.StartMarker))
            return [];
        var startMarker = options.StartMarker.Trim();
        var endMarker = options.EndMarker?.Trim();
        var lines = HtmlText.Lines(body);
        var start = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].TrimEnd(':', ' ').Equals(startMarker, StringComparison.OrdinalIgnoreCase))
            {
                start = i;
                break;
            }
        }

        if (start < 0)
            return [];

        var found = new List<FoundCode>();
        for (var i = start + 1; i < lines.Count && i <= start + MaxLines; i++)
        {
            var line = Bullets().Replace(lines[i], "");
            if (!string.IsNullOrEmpty(endMarker) && line.StartsWith(endMarker, StringComparison.OrdinalIgnoreCase))
                break;
            if (Leading().Match(line) is not { Success: true } m || !CodeText.LooksLikeCode(m.Groups[1].Value))
                continue;
            var code = m.Groups[1].Value;
            var expires = Expiry().Match(line) is { Success: true } e ? CodeText.EndOfDay(e.Groups[1].Value) : null;
            if (found.All(f => !f.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                found.Add(new FoundCode(code, expires));
        }

        return found;
    }
}
