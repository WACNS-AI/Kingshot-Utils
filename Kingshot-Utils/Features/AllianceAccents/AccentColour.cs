using System.Globalization;
using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Features.AllianceAccents;

/// <summary>
/// An alliance's accent for a theme: the owner picks only the hue, each theme fixes lightness and chroma so the text and
/// control contrast of the theme holds for all 360 hues (pinned by a test over every hue). The same numbers are in the theme
/// blocks of <c>02-themes.css</c> as <c>--k-alliance-l</c> and <c>--k-alliance-c</c>.
/// </summary>
public static class AccentColour
{
    public const int HueCount = 360;

    public static bool IsHue(int hue) => hue is >= 0 and < HueCount;

    /// <summary>Auto is Night here: the stylesheet switches it to the Day values on a light device.</summary>
    public static double Lightness(ThemeId theme) =>
        theme switch
        {
            ThemeId.Day => 0.48,
            ThemeId.Ember => 0.76,
            ThemeId.Contrast => 0.88,
            _ => 0.78,
        };

    public static double Chroma(ThemeId theme) =>
        theme switch
        {
            ThemeId.Day => 0.17,
            ThemeId.Ember => 0.15,
            ThemeId.Contrast => 0.16,
            _ => 0.14,
        };

    /// <summary>The accent and the text colour that sits on it, as <c>oklch(L C H)</c> strings.</summary>
    public static (string Accent, string OnAccent) For(int hue, ThemeId theme)
    {
        if (!IsHue(hue))
            throw new ArgumentOutOfRangeException(nameof(hue), hue, "A hue is 0 to 359.");
        var inv = CultureInfo.InvariantCulture;
        var accent = string.Create(inv, $"oklch({Lightness(theme)} {Chroma(theme)} {hue})");
        return (accent, theme == ThemeId.Day ? "oklch(1 0 0)" : "oklch(0 0 0)");
    }
}
