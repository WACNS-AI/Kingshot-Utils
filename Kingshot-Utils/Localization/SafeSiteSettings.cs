using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Settings read for rendering the shell and choosing the request culture. Never throws (except on cancellation):
/// if the store can't be read, the built-in defaults are used, so pages and the error page still render.
/// </summary>
public sealed class SafeSiteSettings(ISiteSettingsService settings, ILogger<SafeSiteSettings> logger)
{
    public async Task<SiteSettings> GetAsync(CancellationToken ct = default)
    {
        try
        {
            return await settings.GetAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Site settings unavailable; rendering with defaults");
            return new SiteSettings();
        }
    }
}

/// <summary>Parsing of culture codes from settings; invalid codes are skipped rather than thrown.</summary>
public static class SiteCultures
{
    /// <summary>A read-only culture for <paramref name="name"/> on the Gregorian calendar, or null if the code is invalid.</summary>
    public static CultureInfo? TryParse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            // Times are shown on the Gregorian calendar; some cultures (ar-SA) default to another one.
            var culture = (CultureInfo)CultureInfo.GetCultureInfo(name.Trim()).Clone();
            if (culture.DateTimeFormat.Calendar is not GregorianCalendar)
            {
                culture.DateTimeFormat.Calendar =
                    culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() ?? new GregorianCalendar();
            }

            return CultureInfo.ReadOnly(culture);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The valid, distinct enabled cultures, never empty (falls back to English).</summary>
    public static IReadOnlyList<CultureInfo> Enabled(SiteSettings s)
    {
        var cultures = s.EnabledCultures
            .Select(TryParse)
            .OfType<CultureInfo>()
            .DistinctBy(c => c.Name)
            .ToList();
        if (cultures.Count == 0)
        {
            cultures.Add(TryParse("en")!);
        }

        return cultures;
    }

    /// <summary>The default culture if it is valid and enabled, otherwise the first enabled culture.</summary>
    public static CultureInfo Default(SiteSettings s, IReadOnlyList<CultureInfo> enabled) =>
        TryParse(s.DefaultCulture) is { } d && enabled.FirstOrDefault(c => c.Name == d.Name) is { } match
            ? match
            : enabled[0];
}
