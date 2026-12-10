using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kingshot_Utils.Features.Insights;

/// <summary>
/// Turns a <see cref="Verdict"/> into the sentence its resource template describes. The templates use <c>{name}</c> placeholders
/// that match the keys of <see cref="Verdict.Args"/>; numbers and dates are formatted in the visitor's culture here, so no
/// page formats them differently.
/// </summary>
public static class VerdictText
{
    public static string Render(string template, IReadOnlyDictionary<string, object?> args, IFormatProvider culture)
    {
        var text = new StringBuilder(template);
        foreach (var (key, value) in args)
            text.Replace("{" + key + "}", Format(value, culture));
        return text.ToString();
    }

    /// <summary>
    /// Like <see cref="Render"/>, but false when a placeholder the template uses has no value (missing or null), so a page can
    /// leave the line out instead of showing a sentence with a hole in it.
    /// </summary>
    public static bool TryRender(string template, IReadOnlyDictionary<string, object?> args, IFormatProvider culture, out string text)
    {
        foreach (Match m in Placeholder.Matches(template))
        {
            if (!args.TryGetValue(m.Groups[1].Value, out var value) || value is null)
            {
                text = string.Empty;
                return false;
            }
        }
        text = Render(template, args, culture);
        return true;
    }

    private static readonly Regex Placeholder = new(@"\{([A-Za-z][A-Za-z0-9_]*)\}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static string Format(object? value, IFormatProvider culture) =>
        value switch
        {
            null => string.Empty,
            DateOnly day => day.ToString("d", culture),
            double d => d.ToString("0.#", culture),
            float f => f.ToString("0.#", culture),
            decimal m => m.ToString("0.#", culture),
            // Ids and counts are shown as written, without thousands separators (a kingdom id such as 1001 stays "1001").
            int or long => Convert.ToString(value, culture) ?? string.Empty,
            IFormattable f => f.ToString(null, culture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
}
