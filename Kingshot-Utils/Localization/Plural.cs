using System.Globalization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// CLDR plural category used as a resource-key suffix ("Data.UpdatedMinutes.Few").
/// Every pluralized key has all five suffixes in every resx; English repeats the Other text.
/// </summary>
public static class Plural
{
    public static string Category(int n, CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName == "ar")
        {
            var mod100 = Math.Abs(n) % 100;
            return n switch
            {
                1 => "One",
                2 => "Two",
                _ when mod100 is >= 3 and <= 10 => "Few",
                _ when mod100 is >= 11 and <= 99 => "Many",
                _ => "Other",
            };
        }

        return n == 1 ? "One" : "Other";
    }

    public static string Key(string baseKey, int n) => $"{baseKey}.{Category(n, CultureInfo.CurrentUICulture)}";
}
