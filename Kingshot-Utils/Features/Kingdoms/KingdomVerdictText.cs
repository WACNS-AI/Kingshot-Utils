using System.Globalization;
using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Features.Kingdoms;

/// <summary>
/// A health verdict as text, through the shared <see cref="VerdictText"/> (one formatter for every page). Null when the text key has no
/// resource, or when the template names a figure the verdict does not carry (the line is left out rather than shown with a hole).
/// </summary>
public static class KingdomVerdictText
{
    public static string? Render(Verdict verdict, Func<string, string?> resource)
    {
        var template = resource(verdict.TextKey);
        return template is not null && VerdictText.TryRender(template, verdict.Args, CultureInfo.CurrentCulture, out var text) ? text : null;
    }
}
