using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Localization;

/// <summary>
/// The "updated N minutes ago" wording pages show under their data. Kept in C# rather than in each view: a Razor code line that
/// starts with "&lt; 1 =&gt;" is read as an HTML tag by newer SDKs (10.0.116 and later), which breaks the view's build.
/// </summary>
public static class DataAgeText
{
    /// <summary>"Just now", then minutes under two hours, hours under two days, then days.</summary>
    public static string Updated(IStringLocalizer l, int minutes)
    {
        if (minutes < 1)
            return l["Data.JustNow"].Value;
        return Scaled(l, "Data.Updated", minutes, minutes);
    }

    /// <summary>The age of a saved copy: like <see cref="Updated"/> but never "just now" (at least one minute).</summary>
    public static string Saved(IStringLocalizer l, int minutes) => Scaled(l, "Data.SavedAge", minutes, Math.Max(1, minutes));

    private static string Scaled(IStringLocalizer l, string family, int minutes, int shownMinutes)
    {
        if (minutes < 120)
            return Text(l, family + "Minutes", shownMinutes);
        if (minutes < 2880)
            return Text(l, family + "Hours", minutes / 60);
        return Text(l, family + "Days", minutes / 1440);
    }

    private static string Text(IStringLocalizer l, string baseKey, int n) => l[Plural.Key(baseKey, n), n].Value;
}
