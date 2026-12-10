using System.Globalization;
using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// A health verdict as text. The insight resource strings name their figures (<c>{pct}</c>, <c>{days}</c>), so the typed
/// <see cref="Verdict.Args"/> are substituted by name, in the visitor's culture. Null when the text key has no resource.
/// </summary>
public static class KingdomVerdictText
{
    public static string? Render(Verdict verdict, Func<string, string?> resource)
    {
        var text = resource(verdict.TextKey);
        if (text is null)
            return null;
        foreach (var (name, value) in verdict.Args)
            text = text.Replace("{" + name + "}", Format(value), StringComparison.Ordinal);
        return text;
    }

    private static string Format(object? value) =>
        value switch
        {
            null => string.Empty,
            double d => d.ToString("0.#", CultureInfo.CurrentCulture),
            float f => f.ToString("0.#", CultureInfo.CurrentCulture),
            decimal m => m.ToString("0.#", CultureInfo.CurrentCulture),
            IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
            _ => value.ToString() ?? string.Empty,
        };
}
