using System.Globalization;

namespace Kingshot_Utils.Features.Shell;

/// <summary>The short name on the header's language button: two Latin capitals ("EN"), or the one Arabic letter "ع".</summary>
public static class LanguageLabels
{
    public static string Short(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName switch
        {
            "ar" => "ع",
            var two => two.ToUpperInvariant(),
        };

    /// <summary>The language written in its own name ("English", "العربية").</summary>
    public static string Own(CultureInfo culture) => culture.TextInfo.ToTitleCase(culture.NativeName);
}
