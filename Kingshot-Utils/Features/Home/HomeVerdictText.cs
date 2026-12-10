using System.Globalization;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Insights;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// Turns a <see cref="Verdict"/> into one sentence in the visitor's language: the resource text has named holes (<c>{pct}</c>, <c>{kid}</c>) and the verdict
/// carries typed values for them, so numbers and dates are formatted here in the visitor's culture. A hole with no value stays empty; text is not encoded
/// here (Razor does that when it writes the line).
/// </summary>
public static partial class HomeVerdictText
{
    public static string Render(IStringLocalizer l, Verdict verdict, IFormatProvider culture)
    {
        var template = l[verdict.TextKey].Value;
        return Hole().Replace(
            template,
            m => verdict.Args.TryGetValue(m.Groups[1].Value, out var value) ? Format(value, culture) : string.Empty
        );
    }

    private static string Format(object? value, IFormatProvider culture) =>
        value switch
        {
            null => string.Empty,
            DateTime d => d.ToString("d MMM", culture),
            DateOnly d => d.ToString("d MMM", culture),
            DateTimeOffset d => d.ToString("d MMM", culture),
            double x => x.ToString("0.#", culture),
            float x => x.ToString("0.#", culture),
            IFormattable f => f.ToString(null, culture),
            _ => value.ToString() ?? string.Empty,
        };

    [GeneratedRegex(@"\{([a-zA-Z]+)\}")]
    private static partial Regex Hole();

    /// <summary>The words a screen reader gets for a verdict's severity (the glyph and the tint are decoration).</summary>
    public static string SeverityKey(VerdictSeverity s) =>
        s switch
        {
            VerdictSeverity.Good => "Home.Sev.Good",
            VerdictSeverity.Warn => "Home.Sev.Warn",
            VerdictSeverity.Bad => "Home.Sev.Bad",
            _ => "Home.Sev.Neutral",
        };
}
