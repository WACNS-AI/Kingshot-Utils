using System.Globalization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// CLDR plural category used as a resource-key suffix ("Data.UpdatedMinutes.Few").
/// Every pluralized key has all five suffixes in every resx; English repeats the Other text.
/// A language has a rule in <see cref="Rules"/> (keyed by two-letter language code) or uses One/Other; adding a language with its own
/// rules is one more row, not a code branch.
/// </summary>
public static class Plural
{
    /// <summary>The five category suffixes a plural key family has in every resx.</summary>
    public static readonly IReadOnlyList<string> Suffixes = ["One", "Two", "Few", "Many", "Other"];

    private static readonly IReadOnlyDictionary<string, Func<int, string>> Rules = new Dictionary<string, Func<int, string>>(StringComparer.OrdinalIgnoreCase)
    {
        ["ar"] = Arabic,
    };

    public static string Category(int n, CultureInfo culture) =>
        Rules.TryGetValue(culture.TwoLetterISOLanguageName, out var rule) ? rule(n) : OneOther(n);

    public static string Key(string baseKey, int n) => $"{baseKey}.{Category(n, CultureInfo.CurrentUICulture)}";

    private static string OneOther(int n) => n == 1 ? "One" : "Other";

    private static string Arabic(int n)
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
}
