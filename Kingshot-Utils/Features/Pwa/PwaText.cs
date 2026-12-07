using System.Globalization;
using System.Resources;

namespace Kingshot_Utils.Features.Pwa;

/// <summary>
/// A site string in a named language, for the two places that cannot use the request's language: the manifest (one answer for
/// every visitor, in the site's default language) and the offline page (one saved copy that shows both languages).
/// </summary>
public static class PwaText
{
    private static readonly ResourceManager Strings = new("Kingshot_Utils.Resources.SharedResource", typeof(PwaText).Assembly);

    public static string Get(string key, CultureInfo culture) => Strings.GetString(key, culture) ?? key;

    public static string Get(string key, string cultureName) => Get(key, CultureInfo.GetCultureInfo(cultureName));
}
